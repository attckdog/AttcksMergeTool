using System.Diagnostics;
using System.IO.Ports;
using System.Runtime.InteropServices;
using System.Text;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>Somewhere TCode lines can be sent.</summary>
public interface ITCodeLink : IDisposable
{
    string Description { get; }

    void Send(string line);
}

/// <summary>A TCode device on a serial (USB) port, such as the SR6.</summary>
public sealed class SerialTCodeLink : ITCodeLink
{
    private readonly SerialPort _port;

    public SerialTCodeLink(string portName, int baudRate, bool dtrRts) {
        _port = new SerialPort(portName, baudRate) {
            NewLine = "\n",
            WriteTimeout = 250,
            ReadTimeout = 250,
            DtrEnable = dtrRts,
            RtsEnable = dtrRts
        };

        _port.Open();
    }

    public string Description => $"{_port.PortName} at {_port.BaudRate:N0} baud";

    public void Send(string line) => _port.WriteLine(line);

    /// <summary>The ports Windows knows of, in a sensible order.</summary>
    public static string[] PortNames() =>
        [.. SerialPort.GetPortNames().Distinct().OrderBy(name => name.Length).ThenBy(name => name, StringComparer.OrdinalIgnoreCase)];

    public void Dispose() {
        // Dispose closes the port. Unplugged already, it fails in whichever way the driver picks,
        // and there is nothing left to close.
        try {
            _port.Dispose();
        } catch (Exception ex) when (DeviceSyncRunner.IsLinkFailure(ex)) {
        }
    }
}

/// <summary>
/// The media time, smoothed. A video player reports its position in coarse steps - VLC
/// often only every few hundred milliseconds - and a device stepping with it would stutter,
/// so between reports the time is carried forward on the system clock.
/// </summary>
public sealed class PlaybackClock
{
    /// <summary>A report this far from the estimate is a seek, not drift, and is taken as is.</summary>
    public const int ResyncThresholdMs = 150;

    private double _baseMs;
    private long _baseAt;
    private long _lastRaw = long.MinValue;
    private bool _running;

    /// <summary>The estimated media time at <paramref name="nowMs"/> on the system clock.</summary>
    public double Now(long rawMs, bool playing, double rate, long nowMs) {
        if (!playing) {
            _running = false;
            _lastRaw = rawMs;
            return rawMs;
        }

        if (!_running) {
            _running = true;
            Rebase(rawMs, nowMs);
            return rawMs;
        }

        double estimate = _baseMs + ((nowMs - _baseAt) * rate);

        if (rawMs != _lastRaw) {
            _lastRaw = rawMs;

            if (Math.Abs(rawMs - estimate) > ResyncThresholdMs) {
                Rebase(rawMs, nowMs);
                return rawMs;
            }

            // Drift is pulled in a little at each report rather than all at once, which would
            // itself be a stutter.
            _baseMs = estimate + ((rawMs - estimate) * 0.1);
            _baseAt = nowMs;
            return _baseMs;
        }

        return estimate;
    }

    private void Rebase(long rawMs, long nowMs) {
        _baseMs = rawMs;
        _baseAt = nowMs;
        _lastRaw = rawMs;
    }
}

/// <summary>
/// Turns the media time into what the device is sent, one step at a time. Pure, so the
/// timing can be tested without a device or a clock.
/// </summary>
public sealed class DeviceSync
{
    /// <summary>
    /// How long the device is given to reach the script after starting, seeking or resuming.
    /// Without it the first command would ask for the whole distance in one update interval.
    /// </summary>
    public const int EaseMs = 600;

    /// <summary>A time this far from where steady playback would have put it counts as a jump.</summary>
    public const int JumpMs = 250;

    /// <summary>The fastest a preview moves, in percent of the axis's travel a second: slow enough to stop in time.</summary>
    public const int PreviewSpeed = 100;

    /// <summary>How long a preview takes over its first move when it is not known where the axis is.</summary>
    public const int PreviewFindMs = 1500;

    /// <summary>A script position changing by less than this between steps counts as holding still.</summary>
    private const double HoldTolerance = 0.05;

    /// <summary>What drives an axis at a step.</summary>
    private enum Driver { Idle, Script, Motion }

    /// <summary>What is known of one axis between steps.</summary>
    private sealed class AxisState
    {
        /// <summary>The last position sent, on the device; null until something is.</summary>
        public double? Sent;

        /// <summary>What drove the axis at the last step.</summary>
        public Driver Driver;

        public bool Homing;
        public double HomeFrom;

        /// <summary>When nothing last started driving the axis, while nothing does.</summary>
        public long? IdleSince;

        public double? LastScript;
        public long LastMoveAt;
        public long EaseUntil;
        public long? LastStepAt;

        /// <summary>How far the motion generator has run: it moves on only while it drives the axis.</summary>
        public double MotionMs;
    }

    private sealed record GeneratorEntry(MotionSettings Settings, object? Source, IReadOnlyList<ActionPoint>? Stroke, ScriptCurve Curve, MotionGenerator? Generator);

    private readonly Dictionary<string, AxisState> _axes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, GeneratorEntry> _generators = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<IReadOnlyList<ActionPoint>, (int MinGapMs, List<(int Start, int End)> Gaps)> _gaps = new(ReferenceEqualityComparer.Instance);
    private readonly object _gate = new();

    private ScriptOverview? _script;
    private double? _lastTarget;
    private long _lastStepAt;
    private long _easeUntil;
    private (string Axis, double Target)? _preview;

    public ScriptOverview? Script {
        get => _script;
        set {
            lock (_gate) {
                _script = value;
                _gaps.Clear();

                // As after a seek: another script can be at the other end of the travel just now,
                // and without this the device would be sent there at full speed.
                _lastTarget = null;
            }
        }
    }

    public IReadOnlyList<AxisRange> Ranges { get; set; } = PlayerSettings.PlainAxes();

    public int OffsetMs { get; set; }

    public int UpdateRateHz { get; set; } = PlayerSettings.DefaultUpdateRateHz;

    public ScriptCurve Curve { get; set; } = ScriptCurve.Smooth;

    public bool AutoHome { get; set; } = true;

    public int AutoHomeDelayMs { get; set; } = 5000;

    public int AutoHomeDurationMs { get; set; } = 3000;

    public bool AutoHomeDuringHolds { get; set; }

    /// <inheritdoc cref="PlayerSettings.MotionWithoutScript"/>
    public bool MotionWithoutScript { get; set; }

    /// <summary>The keyframes of each looped motion script, by path, read ahead of time so a step never touches the disk.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<ActionPoint>> LoopScripts { get; set; } =
        new Dictionary<string, IReadOnlyList<ActionPoint>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>What <see cref="MotionKind.Learned"/> plays, read ahead of time; null until it is, or when nothing was learned.</summary>
    public MotionPatternLibrary? Patterns { get; set; }

    /// <summary>Seeds random motion; each axis gets a different stream from it.</summary>
    public int Seed { get; set; } = Random.Shared.Next();

    public int PeriodMs => Math.Max(1, 1000 / Math.Max(1, UpdateRateHz));

    /// <summary>
    /// The line to send at <paramref name="nowMs"/>, or null when nothing should be sent.
    /// Each command aims where the script will be when the move it asks for completes, so the
    /// device arrives on time rather than one interval late.
    /// </summary>
    /// <remarks>
    /// Each axis is driven by its script, by its motion generator - where it has no script, or
    /// in a long gap in one when the generator fills gaps - or by nothing. An axis nothing
    /// drives (paused, before the script starts, after it ends) is left where it is, then after
    /// <see cref="AutoHomeDelayMs"/> eased to its rest position. Whenever what drives an axis
    /// changes it is given <see cref="EaseMs"/> to catch up, as after a seek. Last, each axis's
    /// speed limit caps how far one command may move it.
    /// </remarks>
    public string? Step(double mediaMs, bool playing, double rate, long nowMs) {
        lock (_gate) {
            if (_preview is { } preview) return StepPreview(preview.Axis, preview.Target, nowMs);

            ScriptOverview? script = _script;
            bool hasScript = script is { Tracks.Count: > 0 };

            if (!hasScript && !MotionWithoutScript) {
                _lastTarget = null;
                return null;
            }

            double target = mediaMs + OffsetMs;
            long globalEase = 0;

            if (playing) {
                if (_lastTarget is not { } last || Math.Abs(target - (last + ((nowMs - _lastStepAt) * rate))) > JumpMs) {
                    _easeUntil = nowMs + EaseMs;
                }

                _lastTarget = target;
                _lastStepAt = nowMs;
                globalEase = _easeUntil;
            } else {
                _lastTarget = null;
            }

            var line = new StringBuilder();
            var scripted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void Add(string? command) {
                if (command is null) return;
                if (line.Length > 0) line.Append(' ');
                line.Append(command);
            }

            foreach (AxisTrack track in script?.Tracks ?? []) {
                if (!TCode.IsDeviceAxis(track.Axis) || track.Actions.Count == 0) continue;
                if (!scripted.Add(track.Axis)) continue;
                if (TCode.RangeFor(Ranges, track.Axis) is not { Enabled: true } range) continue;

                Add(StepAxis(track.Axis, track.Actions, range, target + range.OffsetMs, playing, rate, nowMs, globalEase));
            }

            // Axes the scene has no script for, driven by their generators alone.
            foreach (AxisRange range in Ranges) {
                if (!range.Enabled || !TCode.IsDeviceAxis(range.Axis) || range.Motion.Kind == MotionKind.None) continue;
                if (scripted.Contains(range.Axis)) continue;

                Add(StepAxis(range.Axis, null, range, target + range.OffsetMs, playing, rate, nowMs, globalEase));
            }

            return line.Length == 0 ? null : line.ToString();
        }
    }

    /// <summary>
    /// Moves <paramref name="axis"/> alone to <paramref name="position"/>, in percent of its travel,
    /// for the user to test its limits by hand. Every other axis stays where it is, whatever is
    /// playing, until <see cref="StopPreview"/>.
    /// </summary>
    public void Preview(string axis, double position) {
        lock (_gate) _preview = (axis, Math.Clamp(position, 0, 100));
    }

    /// <summary>Gives the axes back to the script and motion, which ease in as after a seek.</summary>
    public void StopPreview() {
        lock (_gate) {
            if (_preview is null) return;

            _preview = null;
            _lastTarget = null;

            // Forgotten, or auto-home would count the preview as time spent idle and jump to its end.
            foreach (AxisState state in _axes.Values) {
                state.Driver = Driver.Idle;
                state.Homing = false;
                state.IdleSince = null;
                state.LastScript = null;
            }
        }
    }

    /// <summary>Where <paramref name="axis"/> was last sent, in percent of its travel, or null when it never was.</summary>
    public double? PositionOf(string axis) {
        lock (_gate) return _axes.TryGetValue(axis, out AxisState? state) ? state.Sent : null;
    }

    private string? StepPreview(string axis, double target, long nowMs) {
        if (!_axes.TryGetValue(axis, out AxisState? state)) _axes[axis] = state = new AxisState();

        if (state.Sent is not { } from) {
            // Where the axis is now is not known, so it is given a while to get there.
            state.Sent = target;
            state.EaseUntil = nowMs + PreviewFindMs;
            return TCode.Command(axis, target, PreviewFindMs);
        }

        if (nowMs < state.EaseUntil && state.Driver == Driver.Idle) return null;
        if (Math.Abs(target - from) < 0.001) return null;

        int limit = TCode.RangeFor(Ranges, axis).SpeedLimit;
        double reach = (limit > 0 ? Math.Min(limit, PreviewSpeed) : PreviewSpeed) * PeriodMs / 1000.0;

        state.Sent = Math.Clamp(target, from - reach, from + reach);
        return TCode.Command(axis, state.Sent.Value, PeriodMs);
    }

    private string? StepAxis(string axis, IReadOnlyList<ActionPoint>? actions, AxisRange range, double target, bool playing, double rate, long nowMs, long globalEase) {
        if (!_axes.TryGetValue(axis, out AxisState? state)) _axes[axis] = state = new AxisState();

        long sinceLastStep = state.LastStepAt is { } lastStep ? nowMs - lastStep : 0;
        state.LastStepAt = nowMs;

        MotionGenerator? motion = GeneratorFor(axis, range);
        Driver driver = DriverOf(actions, range, motion, target, playing);
        long? idleSince = null;

        if (driver == Driver.Script) {
            // Where the script is about to be, to tell a hold from a move.
            double position = TCode.PositionAt(actions!, (int)Math.Round(target + (PeriodMs * rate)), Curve);

            state.IdleSince = null;
            if (state.LastScript is not { } previous || Math.Abs(position - previous) > HoldTolerance) state.LastMoveAt = nowMs;
            state.LastScript = position;
            if (AutoHomeDuringHolds) idleSince = state.LastMoveAt;
        } else {
            state.LastScript = null;

            if (driver == Driver.Idle) idleSince = state.IdleSince ??= nowMs;
            else state.IdleSince = null;
        }

        double device;
        int interval;

        if (AutoHome && idleSince is { } since && nowMs - since >= AutoHomeDelayMs) {
            double rest = TCode.RestOf(range);

            if (!state.Homing) {
                state.Homing = true;
                state.HomeFrom = state.Sent ?? rest;
            }

            double t = Math.Clamp((nowMs + PeriodMs - since - AutoHomeDelayMs) / (double)Math.Max(1, AutoHomeDurationMs), 0, 1);
            state.Driver = driver;

            if (t >= 1 && state.Sent is { } sent && Math.Abs(sent - rest) < 0.001) return null;

            device = state.HomeFrom + ((rest - state.HomeFrom) * t * t * (3 - (2 * t)));
            interval = PeriodMs;
        } else if (driver == Driver.Idle) {
            // Left where it is until auto-home, if on, takes it.
            state.Homing = false;
            state.Driver = Driver.Idle;
            return null;
        } else {
            bool takenOver = state.Driver != driver || state.Homing;
            if (takenOver) state.EaseUntil = nowMs + EaseMs;
            else if (driver == Driver.Motion) state.MotionMs += sinceLastStep * rate;

            state.Homing = false;
            state.Driver = driver;

            if (driver == Driver.Script) {
                interval = (int)Math.Max(PeriodMs, Math.Max(globalEase, state.EaseUntil) - nowMs);
                device = TCode.ToDevice(TCode.PositionAt(actions!, (int)Math.Round(target + (interval * rate)), Curve), range);
            } else {
                // Motion runs on its own time, so a seek inside a gap is no jump to it - unless it
                // follows the script, when a seek moves it too.
                bool follows = motion!.FollowsScript;
                interval = (int)Math.Max(PeriodMs, Math.Max(follows ? globalEase : 0, state.EaseUntil) - nowMs);

                double position = follows ? motion.ValueAtScript(target + (interval * rate)) : motion.ValueAt(state.MotionMs + (interval * rate));
                device = TCode.ToDevice(position, range);
            }
        }

        if (range.SpeedLimit > 0 && state.Sent is { } from) {
            double reach = range.SpeedLimit * interval / 1000.0;
            device = Math.Clamp(device, from - reach, from + reach);
        }

        state.Sent = device;
        return TCode.Command(axis, device, interval);
    }

    private Driver DriverOf(IReadOnlyList<ActionPoint>? actions, AxisRange range, MotionGenerator? motion, double target, bool playing) {
        if (!playing) return Driver.Idle;
        if (actions is not { Count: > 0 }) return motion is null ? Driver.Idle : Driver.Motion;

        if (motion is not null && range.Motion.FillGaps && InGap(actions, range.Motion.MinGapMs, target)) return Driver.Motion;

        // The approach to the first keyframe starts early enough to arrive on it.
        return target >= actions[0].At - EaseMs && target <= actions[^1].At ? Driver.Script : Driver.Idle;
    }

    /// <summary>
    /// Whether <paramref name="target"/> falls in a gap the generator may fill. It hands back
    /// <see cref="EaseMs"/> before the gap ends, so the device is on the script when it resumes.
    /// </summary>
    private bool InGap(IReadOnlyList<ActionPoint> actions, int minGapMs, double target) {
        if (!_gaps.TryGetValue(actions, out var cached) || cached.MinGapMs != minGapMs) {
            _gaps[actions] = cached = (minGapMs, Gaps(actions, minGapMs));
        }

        foreach ((int start, int end) in cached.Gaps) {
            if (target >= start && (end == int.MaxValue || target <= end - EaseMs)) return true;
        }

        return false;
    }

    /// <summary>
    /// The stretches of <paramref name="actions"/> with nothing happening for at least
    /// <paramref name="minGapMs"/>: runs of holds and long single moves, the lead-in before the
    /// first keyframe, and everything after the last.
    /// </summary>
    public static List<(int Start, int End)> Gaps(IReadOnlyList<ActionPoint> actions, int minGapMs) {
        var gaps = new List<(int Start, int End)>();

        void Add(int start, int end) {
            if (gaps.Count > 0 && gaps[^1].End == start) gaps[^1] = (gaps[^1].Start, end);
            else gaps.Add((start, end));
        }

        if (actions[0].At >= minGapMs) Add(int.MinValue, actions[0].At);

        int? runStart = null;

        for (int i = 0; i + 1 < actions.Count; i++) {
            ActionPoint a = actions[i], b = actions[i + 1];
            bool quiet = Math.Abs(b.Pos - a.Pos) < 1 || b.At - a.At >= minGapMs;

            if (quiet) {
                runStart ??= a.At;
            } else if (runStart is { } start) {
                if (a.At - start >= minGapMs) Add(start, a.At);
                runStart = null;
            }
        }

        if (runStart is { } open && actions[^1].At - open >= minGapMs) Add(open, actions[^1].At);
        Add(actions[^1].At, int.MaxValue);

        return gaps;
    }

    private MotionGenerator? GeneratorFor(string axis, AxisRange range) {
        MotionSettings settings = range.Motion;
        if (settings.Kind == MotionKind.None) return null;

        bool learned = settings.Kind == MotionKind.Learned;
        IReadOnlyList<ActionPoint>? loop = settings.Kind == MotionKind.Script && LoopScripts.TryGetValue(settings.ScriptPath, out var actions) ? actions : null;
        MotionPatternLibrary? patterns = learned ? Patterns : null;
        IReadOnlyList<ActionPoint>? stroke = learned ? StrokeActions() : null;
        object? source = learned ? patterns : loop;

        if (!_generators.TryGetValue(axis, out GeneratorEntry? entry)
            || !ReferenceEquals(entry.Settings, settings) || !ReferenceEquals(entry.Source, source)
            || !ReferenceEquals(entry.Stroke, stroke) || entry.Curve != Curve) {
            // Learned motion takes the same seed on every axis, so the axes move together.
            MotionGenerator? generator = learned
                ? MotionGenerator.CreateLearned(settings, Seed, axis, patterns, stroke)
                : MotionGenerator.Create(settings, AxisSeed(axis), Curve, loop);

            _generators[axis] = entry = new GeneratorEntry(settings, source, stroke, Curve, generator);
        }

        return entry.Generator;
    }

    /// <summary>The scene's stroke script, for learned motion to follow, or null when it has none.</summary>
    private IReadOnlyList<ActionPoint>? StrokeActions() {
        foreach (AxisTrack track in _script?.Tracks ?? []) {
            if (track.Axis.Equals(FunscriptAxisMap.RootAxisId, StringComparison.OrdinalIgnoreCase)) return track.Actions;
        }

        return null;
    }

    /// <summary>The same every run for the same <see cref="Seed"/>, and different for each axis.</summary>
    private int AxisSeed(string axis) {
        int hash = 17;
        foreach (char c in axis.ToUpperInvariant()) hash = unchecked((hash * 31) + c);
        return unchecked(Seed ^ (hash * 0x2545F491));
    }

    /// <summary>
    /// The line that sends every enabled axis to rest, slowly. Recorded as sent, so the speed
    /// limit and the next step start from there and the script eases back in.
    /// </summary>
    public string HomeLine() {
        lock (_gate) {
            foreach (AxisRange range in Ranges) {
                if (!range.Enabled || !TCode.IsDeviceAxis(range.Axis)) continue;
                if (!_axes.TryGetValue(range.Axis, out AxisState? state)) _axes[range.Axis] = state = new AxisState();

                state.Sent = TCode.RestOf(range);
                state.Driver = Driver.Idle;
                state.Homing = false;
            }

            return TCode.Home(Ranges);
        }
    }
}

/// <summary>
/// Runs <see cref="DeviceSync"/> on a thread of its own at the update rate, reading the
/// player's time and sending each step to the link.
/// </summary>
public sealed class DeviceSyncRunner : IDisposable
{
    private readonly ITCodeLink _link;
    private readonly Func<(long TimeMs, bool Playing, double Rate)> _readPlayer;
    private readonly PlaybackClock _clock = new();
    private readonly Thread _thread;
    private volatile bool _running = true;

    public DeviceSyncRunner(ITCodeLink link, DeviceSync sync, Func<(long TimeMs, bool Playing, double Rate)> readPlayer) {
        _link = link;
        Sync = sync;
        _readPlayer = readPlayer;

        _thread = new Thread(Run) { IsBackground = true, Name = "TCode sync", Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    public DeviceSync Sync { get; }

    /// <summary>Raised on the sync thread when the link fails; the runner has stopped by then.</summary>
    public event Action<Exception>? Faulted;

    /// <summary>
    /// Whether <paramref name="ex"/> is how a link says the device has gone. Which one an
    /// unplugged serial port throws depends on its driver.
    /// </summary>
    public static bool IsLinkFailure(Exception ex) =>
        ex is IOException or InvalidOperationException or TimeoutException or UnauthorizedAccessException;

    /// <summary>Sends a line now, outside the update loop - homing the device, for one.</summary>
    public void SendNow(string line) {
        lock (_link) _link.Send(line);
    }

    private void Run() {
        // Sleep is only as fine as the system timer, which is 15.6ms unless asked otherwise -
        // far too coarse for 60 updates a second.
        TimeBeginPeriod(1);
        var stopwatch = Stopwatch.StartNew();

        try {
            long next = 0;

            while (_running) {
                long now = stopwatch.ElapsedMilliseconds;

                if (now >= next) {
                    next = now + Sync.PeriodMs;

                    (long raw, bool playing, double rate) = _readPlayer();
                    double media = _clock.Now(raw, playing, rate, now);

                    if (Sync.Step(media, playing, rate, now) is { } line) {
                        lock (_link) _link.Send(line);
                    }
                }

                Thread.Sleep(1);
            }
        } catch (Exception ex) {
            // Everything, not only a lost link: an exception that leaves a thread ends the app.
            _running = false;
            Faulted?.Invoke(ex);
        } finally {
            TimeEndPeriod(1);
        }
    }

    public void Dispose() {
        _running = false;
        if (Thread.CurrentThread != _thread) _thread.Join(500);
    }

    [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
    private static extern uint TimeBeginPeriod(uint milliseconds);

    [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
    private static extern uint TimeEndPeriod(uint milliseconds);
}

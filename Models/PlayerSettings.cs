namespace AttcksMergeTool.Models;

/// <summary>How the position is drawn between two keyframes.</summary>
public enum ScriptCurve
{
    /// <summary>A monotone cubic: eases into and out of every turn, never past a keyframe.</summary>
    Smooth,

    /// <summary>Straight lines, full speed into each turn.</summary>
    Linear
}

/// <summary>How the library lays out its videos.</summary>
public enum LibraryLayout
{
    /// <summary>One to a line, with a small picture.</summary>
    List,

    /// <summary>Side by side, each under a large picture.</summary>
    Grid
}

/// <summary>One device axis: whether it is driven, the part of its travel a script may use, and how the script is shaped for it.</summary>
public sealed class AxisRange
{
    public string Axis { get; set; } = "L0";

    public bool Enabled { get; set; } = true;

    /// <summary>Script position 0 maps here, as a percentage of the axis's travel.</summary>
    public int Min { get; set; }

    /// <summary>Script position 100 maps here.</summary>
    public int Max { get; set; } = 100;

    /// <summary>
    /// Where the axis sits when nothing drives it, as a script position (0 to 100): homing
    /// and auto-home go here, and <see cref="Scale"/> stretches about it.
    /// </summary>
    public int Rest { get; set; } = 50;

    /// <summary>Stroke size as a percentage: 50 halves each move about the rest position, 200 doubles it.</summary>
    public int Scale { get; set; } = 100;

    /// <summary>Flip the script, for a device mounted or a script made the other way round.</summary>
    public bool Invert { get; set; }

    /// <summary>The fastest the axis may move, in percent of its travel a second. 0 is no limit.</summary>
    public int SpeedLimit { get; set; }

    /// <summary>Added to the player's script offset for this axis alone. Positive sends it earlier.</summary>
    public int OffsetMs { get; set; }

    /// <summary>Motion made up for the axis where its script does not drive it.</summary>
    public MotionSettings Motion { get; set; } = new();

    /// <summary>Middle for the motion axes; off for vibration and the auxiliary (pump, suction) ones.</summary>
    public static int DefaultRest(string axis) =>
        axis.StartsWith('V') || axis.StartsWith('v') || axis.StartsWith('A') || axis.StartsWith('a') ? 0 : 50;

    public AxisRange Clone() {
        AxisRange copy = (AxisRange)MemberwiseClone();
        copy.Motion = (Motion ?? new MotionSettings()).Clone();
        return copy;
    }
}

/// <summary>Everything the player remembers: where the videos and scripts are, and the device.</summary>
public sealed class PlayerSettings
{
    /// <summary>The SR6's six axes, the ones a TCode device is sent when nothing says otherwise.</summary>
    public static readonly string[] StandardAxes = ["L0", "L1", "L2", "R0", "R1", "R2"];

    public const int DefaultBaudRate = 115200;
    public const int DefaultUpdateRateHz = 100;
    public const int DefaultOffsetMs = 100;
    public const int MinScale = 10;
    public const int MaxScale = 400;
    public const int MaxSpeedLimit = 5000;

    public List<string> VideoFolders { get; set; } = [];

    /// <summary>Searched as well as the video folders themselves, which are always searched.</summary>
    public List<string> ScriptFolders { get; set; } = [];

    public bool IncludeSubfolders { get; set; } = true;

    /// <summary>
    /// Whether opening the player looks for folders that changed since the last scan. The saved
    /// library shows straight away either way; this only reads each folder's timestamp, in the
    /// background, and lists again just the folders whose timestamp moved.
    /// </summary>
    public bool CheckForChangesOnOpen { get; set; } = true;

    public bool ShowScript { get; set; } = true;

    /// <summary>Whether the player lists what plays next beside the picture.</summary>
    public bool ShowQueue { get; set; } = true;

    /// <summary>0 to 100.</summary>
    public int Volume { get; set; } = 80;

    // --- Device ---

    /// <summary>The COM port the device is on, such as COM3. Empty until one is chosen.</summary>
    public string SerialPort { get; set; } = string.Empty;

    public int BaudRate { get; set; } = DefaultBaudRate;

    /// <summary>
    /// Raise DTR and RTS when the port opens. Off by default: on many ESP32 boards, the SR6's
    /// included, toggling them resets the board.
    /// </summary>
    public bool DtrRts { get; set; }

    /// <summary>How many position updates a second are sent.</summary>
    public int UpdateRateHz { get; set; } = DefaultUpdateRateHz;

    /// <summary>
    /// Shifts the script against the video, in milliseconds. Positive sends each position
    /// earlier, to make up for a device that lags behind the picture.
    /// </summary>
    public int OffsetMs { get; set; } = DefaultOffsetMs;

    public List<AxisRange> Axes { get; set; } = DefaultAxes();

    public ScriptCurve Curve { get; set; } = ScriptCurve.Smooth;

    /// <summary>
    /// Ease each axis to its rest position once the script stops driving it: paused, before
    /// the script starts or after it ends - and, with <see cref="AutoHomeDuringHolds"/>, in a
    /// long hold inside it.
    /// </summary>
    public bool AutoHome { get; set; } = true;

    /// <summary>How long an axis is left alone before auto-home starts.</summary>
    public int AutoHomeDelayMs { get; set; } = 1000;

    /// <summary>How long the move to rest takes.</summary>
    public int AutoHomeDurationMs { get; set; } = 3000;

    /// <summary>Also home when the script holds one position longer than the delay.</summary>
    public bool AutoHomeDuringHolds { get; set; }

    /// <summary>
    /// Run the axes' motion generators on a video with no script at all. Off, they only add to
    /// a scene that has one, so a video without a script leaves the device alone.
    /// </summary>
    public bool MotionWithoutScript { get; set; } = true;

    // --- Library ---

    /// <summary>Whether the library shows only one of several videos that are the same file.</summary>
    public bool HideCopies { get; set; } = true;

    public LibraryLayout Layout { get; set; } = LibraryLayout.List;

    /// <summary>
    /// Whether a video's picture in the library moves while the pointer is on it. Off by default, as
    /// each preview takes a moment to make and far more room than a picture.
    /// </summary>
    public bool AnimatedPreviews { get; set; }

    /// <summary>Whether the pictures of all the videos on show move, all the time, wherever the pointer is.</summary>
    public bool AlwaysPlayPreviews { get; set; }

    /// <summary>Videos marked as favourites, by full path.</summary>
    public List<string> Favorites { get; set; } = [];

    /// <summary>Videos marked to be deleted, by full path. Nothing is deleted until asked.</summary>
    public List<string> DeleteFlags { get; set; } = [];

    /// <summary>Scripts linked to a video they are not named for. See <see cref="AddAlternate"/>.</summary>
    public List<ScriptAlternate> Alternates { get; set; } = [];

    /// <summary>The main script picked for a video that has several, by the video's full path. Absent for the default.</summary>
    public Dictionary<string, string> ScriptChoices { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Services.PlayerFilter Filter { get; set; } = new();

    public List<Playlist> Playlists { get; set; } = [];

    /// <summary>The user's own tags. A tag is a named set of videos, so it is kept just as a playlist is.</summary>
    public List<Playlist> Tags { get; set; } = [];

    /// <summary>What the library shows: every video, a playlist, an author and so on.</summary>
    public Services.LibraryCategory Category { get; set; } = Services.LibraryCategory.All;

    /// <summary>The headings down the side of the library whose rows are folded away, by their text.</summary>
    public List<string> CollapsedSections { get; set; } = [];

    /// <summary>Start a playlist again from the top once its last video ends.</summary>
    public bool RepeatPlaylist { get; set; }

    /// <summary>Pick the next video at random from the list, rather than going down it.</summary>
    public bool Shuffle { get; set; }

    /// <summary>Links a script to every video called <paramref name="video"/>. False when it was linked already.</summary>
    public bool AddAlternate(string video, string script) {
        if (HasAlternate(video, script)) return false;

        Alternates.Add(new ScriptAlternate { Video = video, Script = script });
        return true;
    }

    public bool HasAlternate(string video, string script) => Alternates.Any(known => IsLink(known, video, script));

    public void RemoveAlternate(string video, string script) => Alternates.RemoveAll(known => IsLink(known, video, script));

    private static bool IsLink(ScriptAlternate alternate, string video, string script) =>
        string.Equals(alternate.Video, video, StringComparison.OrdinalIgnoreCase) && string.Equals(alternate.Script, script, StringComparison.OrdinalIgnoreCase);

    /// <summary>The playlist named <paramref name="name"/>, case ignored, or null.</summary>
    public Playlist? FindPlaylist(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Playlists.FirstOrDefault(playlist => string.Equals(playlist.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>The tag named <paramref name="name"/>, case ignored, or null.</summary>
    public Playlist? FindTag(string? name) =>
        string.IsNullOrWhiteSpace(name) ? null : Tags.FirstOrDefault(tag => string.Equals(tag.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The SR6 setup the player starts with, carried over from a tuned MultiFunPlayer profile:
    /// each axis's travel, L0 a little earlier than the rest, and motion on every axis that
    /// runs where its script does not and fills its gaps.
    /// </summary>
    /// <remarks>
    /// MultiFunPlayer's motion speeds become periods here: a pattern at speed s repeats every
    /// 4/s seconds. Its random motion is a different noise, so the period chosen (2.4s for its
    /// speed 0.3) only gives a similar pace. Its gaps of any length become gaps of at least 1s,
    /// the shortest this player takes.
    /// </remarks>
    public static List<AxisRange> DefaultAxes() => [
        Tuned("L0", 29, 100, offsetMs: 200, new MotionSettings { Kind = MotionKind.Pattern, Shape = PatternShape.Sine, PeriodMs = 2857, Min = 2 }),
        Tuned("L1", 0, 100, offsetMs: 0, new MotionSettings { Kind = MotionKind.Random, PeriodMs = 2400 }),
        Tuned("L2", 11, 87, offsetMs: 0, new MotionSettings { Kind = MotionKind.Random, PeriodMs = 2400 }),
        Tuned("R0", 1, 99, offsetMs: 0, new MotionSettings { Kind = MotionKind.Pattern, Shape = PatternShape.Triangle, PeriodMs = 2105 }),
        Tuned("R1", 20, 81, offsetMs: 0, new MotionSettings { Kind = MotionKind.Random, PeriodMs = 2400 }),
        Tuned("R2", 0, 75, offsetMs: 0, new MotionSettings { Kind = MotionKind.Random, PeriodMs = 2400 })
    ];

    /// <summary>The standard axes at full travel with nothing added: what the device gets when nothing is tuned.</summary>
    public static List<AxisRange> PlainAxes() => [.. StandardAxes.Select(axis => new AxisRange { Axis = axis })];

    private static AxisRange Tuned(string axis, int min, int max, int offsetMs, MotionSettings motion) {
        motion.FillGaps = true;
        motion.MinGapMs = 1000;

        return new AxisRange { Axis = axis, Min = min, Max = max, OffsetMs = offsetMs, Motion = motion };
    }

    public PlayerSettings Clone() {
        PlayerSettings copy = (PlayerSettings)MemberwiseClone();
        copy.VideoFolders = [.. VideoFolders];
        copy.ScriptFolders = [.. ScriptFolders];
        copy.Axes = [.. Axes.Select(axis => axis.Clone())];
        copy.Favorites = [.. Favorites];
        copy.DeleteFlags = [.. DeleteFlags];
        copy.Alternates = [.. Alternates.Select(alternate => new ScriptAlternate { Video = alternate.Video, Script = alternate.Script })];
        copy.ScriptChoices = new Dictionary<string, string>(ScriptChoices, StringComparer.OrdinalIgnoreCase);
        copy.Filter = Filter.Clone();
        copy.Playlists = [.. Playlists.Select(playlist => playlist.Clone())];
        copy.Tags = [.. Tags.Select(tag => tag.Clone())];
        copy.CollapsedSections = [.. CollapsedSections];

        return copy;
    }

    /// <summary>Repairs what a hand-edit could leave behind, in place.</summary>
    public void Normalize() {
        VideoFolders = CleanFolders(VideoFolders);
        ScriptFolders = CleanFolders(ScriptFolders);
        SerialPort = (SerialPort ?? string.Empty).Trim();
        Favorites = CleanFolders(Favorites);
        DeleteFlags = CleanFolders(DeleteFlags);
        Alternates = [.. (Alternates ?? [])
            .Where(alternate => !string.IsNullOrWhiteSpace(alternate?.Video) && !string.IsNullOrWhiteSpace(alternate.Script))
            .DistinctBy(alternate => (alternate.Video.ToUpperInvariant(), alternate.Script.ToUpperInvariant()))];

        // Read back from JSON, the keys would be case-sensitive.
        var choices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach ((string video, string script) in ScriptChoices ?? []) {
            if (!string.IsNullOrWhiteSpace(script)) choices[video] = script;
        }
        ScriptChoices = choices;

        Filter ??= new Services.PlayerFilter();
        Filter.Text ??= string.Empty;
        Playlists = Playlist.CleanAll(Playlists);
        Tags = Playlist.CleanAll(Tags);
        Category ??= Services.LibraryCategory.All;
        CollapsedSections = [.. (CollapsedSections ?? []).Where(section => !string.IsNullOrWhiteSpace(section)).Distinct()];

        Volume = Math.Clamp(Volume, 0, 100);
        BaudRate = BaudRate > 0 ? BaudRate : DefaultBaudRate;
        UpdateRateHz = Math.Clamp(UpdateRateHz, 10, 200);
        OffsetMs = Math.Clamp(OffsetMs, -1000, 1000);
        if (!Enum.IsDefined(Curve)) Curve = ScriptCurve.Smooth;
        if (!Enum.IsDefined(Layout)) Layout = LibraryLayout.List;
        AutoHomeDelayMs = Math.Clamp(AutoHomeDelayMs, 0, 60_000);
        AutoHomeDurationMs = Math.Clamp(AutoHomeDurationMs, 0, 30_000);

        // Every standard axis present exactly once, in order; extra ones a user added are kept.
        var axes = (Axes ?? []).Where(axis => !string.IsNullOrWhiteSpace(axis?.Axis))
            .GroupBy(axis => axis.Axis.Trim().ToUpperInvariant())
            .ToDictionary(group => group.Key, group => group.First());

        List<AxisRange> defaults = DefaultAxes();
        Axes = [.. StandardAxes.Select(axis => axes.GetValueOrDefault(axis) ?? defaults.First(standard => standard.Axis == axis))
            .Concat(axes.Where(pair => !StandardAxes.Contains(pair.Key)).Select(pair => pair.Value))];

        foreach (AxisRange axis in Axes) {
            axis.Axis = axis.Axis.Trim().ToUpperInvariant();
            axis.Min = Math.Clamp(axis.Min, 0, 100);
            axis.Max = Math.Clamp(axis.Max, 0, 100);
            axis.Rest = Math.Clamp(axis.Rest, 0, 100);
            axis.Scale = Math.Clamp(axis.Scale, MinScale, MaxScale);
            axis.SpeedLimit = Math.Clamp(axis.SpeedLimit, 0, MaxSpeedLimit);
            axis.OffsetMs = Math.Clamp(axis.OffsetMs, -1000, 1000);
            axis.Motion ??= new MotionSettings();
            axis.Motion.Normalize();
        }
    }

    internal static List<string> CleanFolders(List<string>? folders) =>
        [.. (folders ?? [])
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)];
}

using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>A moving preview that is wanted on show.</summary>
/// <param name="Size">The size it is drawn at.</param>
internal sealed record PreviewRequest(string Video, FileStamp? Stamp, int? DurationMs, Size Size);

/// <summary>
/// Plays moving previews: of the one video whose picture the pointer rests on, or of every video on
/// show. A preview is made the first time it is wanted, as those of a whole library take a long time
/// and gigabytes, unless the user has them all made from the settings.
/// </summary>
/// <param name="hold">Whether to put off making those that are not pointed at, as while a video plays.</param>
/// <param name="redraw">Has the picture of the video at a path drawn again.</param>
/// <remarks>Used on the UI thread.</remarks>
internal sealed class PreviewPlayer : IDisposable
{
    /// <summary>How long a picture has to be wanted, so that passing over the list, or scrolling through it, makes nothing.</summary>
    private const int RestMs = 250;

    private const int HoldMs = 1000;

    private sealed class Clip(PreviewRequest request, bool patient)
    {
        public readonly PreviewRequest Request = request;
        public readonly bool Patient = patient;
        public readonly long Due = Environment.TickCount64 + RestMs;
        public readonly CancellationTokenSource Stopping = new();
        public bool Started;
        public bool Loading;
        public List<Bitmap> Frames = [];
        public int Frame;
    }

    private readonly ThumbnailStore _store;
    private readonly Func<bool> _hold;
    private readonly Action<string> _redraw;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = ThumbnailStore.PreviewFrameMs };

    private readonly Dictionary<string, Clip> _clips = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>One at a time, as ffmpeg makes a preview on every thread there is.</summary>
    private readonly SemaphoreSlim _making = new(1);
    private readonly SemaphoreSlim _reading = new(2);

    public PreviewPlayer(ThumbnailStore store, Func<bool> hold, Action<string> redraw) {
        _store = store;
        _hold = hold;
        _redraw = redraw;
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>The frame to draw in place of the video's picture, or null.</summary>
    public Image? FrameOf(string video) => _clips.TryGetValue(video, out Clip? clip) && clip.Frames.Count > 0 ? clip.Frames[clip.Frame] : null;

    /// <summary>Whether to say that the video's preview is on its way.</summary>
    public bool IsLoading(string video) => _clips.TryGetValue(video, out Clip? clip) && clip.Loading;

    /// <summary>
    /// Plays these and no others. Those playing already carry on, and one still being made that is no
    /// longer wanted is given up.
    /// </summary>
    /// <param name="patient">Whether they are merely on show, rather than pointed at, so that making them can wait.</param>
    public void Show(IReadOnlyList<PreviewRequest> wanted, bool patient) {
        var kept = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (PreviewRequest request in wanted) {
            if (_clips.TryGetValue(request.Video, out Clip? clip) && clip.Request == request && clip.Patient == patient) kept.Add(request.Video);
        }

        foreach ((string video, Clip clip) in _clips.Where(pair => !kept.Contains(pair.Key)).ToList()) {
            _clips.Remove(video);
            bool changed = clip.Loading || clip.Frames.Count > 0;
            Stop(clip);
            if (changed) _redraw(video);
        }

        foreach (PreviewRequest request in wanted) _clips.TryAdd(request.Video, new Clip(request, patient));

        _timer.Enabled = _clips.Count > 0;
    }

    /// <summary>Plays none.</summary>
    public void Clear() => Show([], patient: false);

    private void Tick() {
        long now = Environment.TickCount64;

        foreach ((string video, Clip clip) in _clips) {
            if (clip.Frames.Count > 0) {
                clip.Frame = (clip.Frame + 1) % clip.Frames.Count;
                _redraw(video);
            } else if (!clip.Started && now >= clip.Due) {
                clip.Started = true;
                _ = LoadAsync(clip);
            }
        }
    }

    private async Task LoadAsync(Clip clip) {
        (string video, FileStamp? stamp, int? durationMs, Size size) = clip.Request;
        CancellationToken stopping = clip.Stopping.Token;
        List<Bitmap> frames = [];

        void SetLoading(bool loading) {
            if (clip.Loading == loading || stopping.IsCancellationRequested) return;
            clip.Loading = loading;
            _redraw(video);
        }

        try {
            // One that is only to be read is there too soon to say so on every picture.
            if (!clip.Patient) SetLoading(true);

            string? path = _store.PreviewPathOf(video, stamp);

            if (!File.Exists(path)) {
                await _making.WaitAsync(stopping);

                try {
                    while (clip.Patient && _hold()) await Task.Delay(HoldMs, stopping);

                    SetLoading(true);
                    path = await Task.Run(() => _store.EnsurePreviewAsync(video, stamp, durationMs, stopping), stopping);
                } finally {
                    _making.Release();
                }
            }

            if (path is not null) {
                await _reading.WaitAsync(stopping);

                try {
                    frames = await Task.Run(() => ReadFrames(path, size, stopping), stopping);
                } finally {
                    _reading.Release();
                }
            }
        } catch (OperationCanceledException) {
            return;
        }

        // No longer wanted, since the last frame was read.
        if (stopping.IsCancellationRequested) {
            Free(frames);
            return;
        }

        clip.Loading = false;
        clip.Frames = frames;
        _redraw(video);
    }

    /// <summary>Every frame at the size it is drawn, read ahead as each builds on the one before.</summary>
    private static List<Bitmap> ReadFrames(string path, Size size, CancellationToken cancellationToken) {
        var frames = new List<Bitmap>();

        try {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using Image gif = Image.FromStream(stream);
            int count = gif.GetFrameCount(FrameDimension.Time);

            for (int i = 0; i < count; i++) {
                cancellationToken.ThrowIfCancellationRequested();
                gif.SelectActiveFrame(FrameDimension.Time, i);

                var frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
                frames.Add(frame);

                using Graphics g = Graphics.FromImage(frame);
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(gif, new Rectangle(Point.Empty, size));
            }

            return frames;
        } catch (OperationCanceledException) {
            Free(frames);
            throw;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException) {
            Free(frames);
            return [];
        }
    }

    private static void Stop(Clip clip) {
        clip.Stopping.Cancel();
        clip.Loading = false;
        Free(clip.Frames);
        clip.Frames = [];
    }

    private static void Free(List<Bitmap> frames) {
        foreach (Bitmap frame in frames) frame.Dispose();
    }

    public void Dispose() {
        _timer.Dispose();
        foreach (Clip clip in _clips.Values) Stop(clip);
        _clips.Clear();
    }
}

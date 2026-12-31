using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// Plays the moving preview of the one video whose picture the pointer rests on. A preview is made
/// the first time it is wanted, as those of a whole library take a long time and gigabytes, unless the user has them all made from the settings.
/// </summary>
/// <param name="redraw">Has the video at a path drawn again.</param>
internal sealed class HoverPreview : IDisposable
{
    /// <summary>How long the pointer has to rest, so that passing over the list makes nothing.</summary>
    private const int RestMs = 250;

    private readonly ThumbnailStore _store;
    private readonly Action<string> _redraw;
    private readonly System.Windows.Forms.Timer _timer = new();

    private string? _video;
    private Func<CancellationToken, Task<string?>>? _make;
    private Size _size;
    private CancellationTokenSource? _loading;
    private List<Bitmap> _frames = [];
    private int _frame;

    public HoverPreview(ThumbnailStore store, Action<string> redraw) {
        _store = store;
        _redraw = redraw;
        _timer.Tick += (_, _) => Tick();
    }

    /// <summary>The frame to draw in place of the video's picture, or null.</summary>
    public Image? FrameOf(string video) => _frames.Count > 0 && string.Equals(video, _video, StringComparison.OrdinalIgnoreCase) ? _frames[_frame] : null;

    /// <summary>Whether the video's preview is being made or read.</summary>
    public bool IsLoading(string video) => _loading is not null && _frames.Count == 0 && string.Equals(video, _video, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tells it the pointer is on the picture of <paramref name="video"/>.</summary>
    public void Enter(string video, FileStamp? stamp, int? durationMs, Size size) {
        if (string.Equals(video, _video, StringComparison.OrdinalIgnoreCase)) return;

        Leave();
        _video = video;
        _size = size;
        _make = token => _store.EnsurePreviewAsync(video, stamp, durationMs, token);
        _timer.Interval = RestMs;
        _timer.Start();
    }

    /// <summary>Tells it the pointer is on no picture. One still being made is given up.</summary>
    public void Leave() {
        if (_video is not { } video) return;

        _video = null;
        _timer.Stop();
        bool changed = _loading is not null;
        _loading?.Cancel();
        _loading = null;

        if (!changed) return;

        Free(_frames);
        _frames = [];
        _frame = 0;
        _redraw(video);
    }

    private void Tick() {
        if (_video is not { } video) return;

        if (_frames.Count > 0) {
            _frame = (_frame + 1) % _frames.Count;
            _redraw(video);
            return;
        }

        _timer.Stop();
        Load();
    }

    private async void Load() {
        if (_make is not { } make || _video is not { } video) return;

        var loading = new CancellationTokenSource();
        _loading = loading;
        _redraw(video);
        Size size = _size;
        List<Bitmap> frames;

        try {
            frames = await Task.Run(async () => await make(loading.Token) is { } path ? ReadFrames(path, size, loading.Token) : []);
        } catch (OperationCanceledException) {
            return;
        }

        // The pointer has moved on meanwhile.
        if (_loading != loading) {
            Free(frames);
            return;
        }

        if (frames.Count == 0) {
            _loading = null;
            _redraw(video);
            return;
        }

        _frames = frames;
        _frame = 0;
        _timer.Interval = ThumbnailStore.PreviewFrameMs;
        _timer.Start();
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

    private static void Free(List<Bitmap> frames) {
        foreach (Bitmap frame in frames) frame.Dispose();
    }

    public void Dispose() {
        _video = null;
        _loading?.Cancel();
        _loading = null;
        _timer.Dispose();
        Free(_frames);
        _frames = [];
    }
}

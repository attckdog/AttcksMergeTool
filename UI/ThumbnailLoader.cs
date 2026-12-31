using System.Drawing.Drawing2D;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The library's pictures: those of the rows on show first, the newest asked for before older
/// ones, and those of the rest of the library made in the background meanwhile.
/// </summary>
/// <remarks>Made and used on the UI thread, which <see cref="Loaded"/> is raised on too.</remarks>
internal sealed class ThumbnailLoader : IDisposable
{
    private const int Workers = 2;

    /// <summary>Pictures kept in memory: many screenfuls, at around 50 KB each in the list and 130 KB or more in the grid.</summary>
    private const int Kept = 600;

    /// <summary>Requests that wait at most. Older ones are for rows long scrolled past. More than the grid shows at once on a large screen.</summary>
    private const int Waiting = 150;

    private readonly ThumbnailStore _store;
    private readonly Func<bool> _hold;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly CancellationTokenSource _closing = new();

    private readonly Dictionary<string, Image?> _images = new(StringComparer.OrdinalIgnoreCase);
    private readonly Queue<string> _order = new();
    private readonly HashSet<string> _asked = new(StringComparer.OrdinalIgnoreCase);

    private readonly LinkedList<Request> _wanted = new();
    private readonly SemaphoreSlim _signal = new(0);
    private CancellationTokenSource? _filling;

    /// <summary>The size the pictures are kept at, which is that of the last one asked for.</summary>
    private Size _size;

    private bool _disposed;

    private sealed record Request(string Video, FileStamp? Stamp, int? DurationMs, Size Size);

    /// <param name="hold">Whether to leave the background ones for now, as while a video plays. Read on a background thread.</param>
    public ThumbnailLoader(ThumbnailStore store, Func<bool> hold) {
        _store = store;
        _hold = hold;
        for (int i = 0; i < Workers; i++) _ = Task.Run(WorkAsync);
    }

    /// <summary>Raised with a video's path when its picture is ready to be drawn.</summary>
    public event Action<string>? Loaded;

    /// <summary>The video's picture if it is loaded; otherwise null, and it is fetched.</summary>
    public Image? Get(string video, FileStamp? stamp, int? durationMs, Size size) {
        if (size != _size) {
            Forget();
            _size = size;
        }

        if (_images.TryGetValue(video, out Image? image)) return image;
        if (!_asked.Add(video)) return null;

        lock (_wanted) {
            _wanted.AddFirst(new Request(video, stamp, durationMs, size));

            if (_wanted.Count > Waiting) {
                _asked.Remove(_wanted.Last!.Value.Video);
                _wanted.RemoveLast();
                return null;
            }
        }

        _signal.Release();
        return null;
    }

    /// <summary>Drops every picture, as they are to be drawn at another size.</summary>
    private void Forget() {
        lock (_wanted) _wanted.Clear();
        foreach (Image? image in _images.Values) image?.Dispose();
        _images.Clear();
        _order.Clear();
        _asked.Clear();
    }

    /// <summary>Drops the video's picture from memory, as there is a new one on disk, and has it drawn again.</summary>
    public void Refresh(string video) {
        if (_disposed || !_images.Remove(video, out Image? old)) return;

        old?.Dispose();
        _asked.Remove(video);
        Loaded?.Invoke(video);
    }

    /// <summary>Makes the pictures these videos do not have yet, one at a time, in the background.</summary>
    public void Fill(IReadOnlyList<(string Video, FileStamp? Stamp, int? DurationMs)> videos) {
        _filling?.Cancel();
        var filling = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _filling = filling;

        _ = Task.Run(async () => {
            try {
                foreach ((string video, FileStamp? stamp, int? duration) in videos) {
                    filling.Token.ThrowIfCancellationRequested();
                    if (File.Exists(_store.PathOf(video, stamp))) continue;

                    while (_hold()) await Task.Delay(2000, filling.Token);
                    await _store.EnsureAsync(video, stamp, duration, filling.Token);
                }
            } catch (OperationCanceledException) {
                // The library changed, and is started on again, or the app is closing.
            }
        });
    }

    private async Task WorkAsync() {
        try {
            while (true) {
                await _signal.WaitAsync(_closing.Token);

                Request request;
                lock (_wanted) {
                    if (_wanted.First is not { } first) continue;

                    request = first.Value;
                    _wanted.RemoveFirst();
                }

                string? path = await _store.EnsureAsync(request.Video, request.Stamp, request.DurationMs, _closing.Token);
                Image? image = path is null ? null : Load(path, request.Size);

                if (_ui is null) Keep(request, image);
                else _ui.Post(_ => Keep(request, image), null);
            }
        } catch (OperationCanceledException) {
            // The app is closing.
        }
    }

    /// <summary>The picture at the size it is drawn, which takes a fraction of the memory.</summary>
    private static Bitmap? Load(string path, Size size) {
        try {
            using var stream = new MemoryStream(File.ReadAllBytes(path));
            using Image full = Image.FromStream(stream);

            var image = new Bitmap(size.Width, size.Height);
            using Graphics g = Graphics.FromImage(image);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.DrawImage(full, new Rectangle(Point.Empty, size));

            return image;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException) {
            return null;
        }
    }

    private void Keep(Request request, Image? image) {
        // Asked for before the size changed, and asked for again since if it is still on show.
        if (_disposed || request.Size != _size) {
            image?.Dispose();
            return;
        }

        string video = request.Video;
        if (_images.Remove(video, out Image? old)) old?.Dispose();

        _images[video] = image;
        _order.Enqueue(video);

        while (_order.Count > Kept) {
            string oldest = _order.Dequeue();
            if (_images.Remove(oldest, out Image? gone)) gone?.Dispose();
            _asked.Remove(oldest);
        }

        Loaded?.Invoke(video);
    }

    public void Dispose() {
        if (_disposed) return;
        _disposed = true;

        _closing.Cancel();
        foreach (Image? image in _images.Values) image?.Dispose();
        _images.Clear();
    }
}

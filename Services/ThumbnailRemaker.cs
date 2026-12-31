namespace AttcksMergeTool.Services;

/// <summary>
/// Makes the pictures of the whole library again, or its moving previews, when the user asks for it, in the background.
/// Each old one stays until its replacement is there, so stopping halfway loses nothing.
/// </summary>
/// <param name="videos">The videos of the library, or none while it is still being read.</param>
/// <param name="previews">Whether it makes the moving previews rather than the still pictures.</param>
/// <param name="hold">Whether to wait for now, as while a video plays. Read on a background thread.</param>
/// <remarks>Used on the UI thread, which the events are raised on too.</remarks>
public sealed class ThumbnailRemaker(
    ThumbnailStore store,
    Func<IReadOnlyList<(string Video, FileStamp? Stamp, int? DurationMs)>> videos,
    Func<bool> hold,
    bool previews = false) : IDisposable
{
    /// <summary>A preview is made on every thread already, so one at a time.</summary>
    private readonly int _workers = previews ? 1 : 2;

    private readonly string _noun = previews ? "preview" : "thumbnail";
    private const int HoldMs = 1000;

    /// <summary>One go at it. Its own counts, as one that was stopped may still be finishing when the next starts.</summary>
    private sealed class Run(int total)
    {
        public readonly CancellationTokenSource Stopping = new();
        public readonly int Total = total;
        public int Made;
        public int Failed;
        public volatile bool Holding;
    }

    private Run? _run;
    private string _outcome = string.Empty;

    /// <summary>Raised with a video's path when its new picture is there.</summary>
    public event Action<string>? Made;

    /// <summary>Raised when <see cref="Status"/> has changed.</summary>
    public event Action? Changed;

    /// <summary>Raised with how it went when every video has been done, but not when it was stopped.</summary>
    public event Action<string>? Finished;

    public bool Running => _run is not null;

    /// <summary>How far it is, or how the last go went. Empty before the first.</summary>
    public string Status {
        get {
            if (_run is not { } run) return _outcome;

            string progress = $"Making {_noun}s: {run.Made + run.Failed:N0} of {run.Total:N0}";
            return run.Holding ? progress + " (waiting while a video plays)" : progress;
        }
    }

    /// <summary>Starts on every video, unless it is at it already. The task ends when it is done or stopped.</summary>
    public async Task StartAsync() {
        if (Running) return;

        IReadOnlyList<(string Video, FileStamp? Stamp, int? DurationMs)> all = videos();
        if (all.Count == 0) {
            _outcome = "No videos to do yet. The library is empty, or is still being read.";
            Changed?.Invoke();
            return;
        }

        var run = new Run(all.Count);
        _run = run;
        Changed?.Invoke();

        // Comes back to the UI thread. Null is for a change of status alone.
        IProgress<string?> report = new Progress<string?>(video => {
            if (video is not null) Made?.Invoke(video);
            if (_run == run) Changed?.Invoke();
        });

        try {
            var options = new ParallelOptions { MaxDegreeOfParallelism = _workers, CancellationToken = run.Stopping.Token };
            await Task.Run(() => Parallel.ForEachAsync(MissingFirst(all), options, async (item, token) => {
                while (hold()) {
                    run.Holding = true;
                    report.Report(null);
                    await Task.Delay(HoldMs, token);
                }
                run.Holding = false;

                bool made = previews
                    ? await store.RemakePreviewAsync(item.Video, item.Stamp, item.DurationMs, token)
                    : await store.RemakeAsync(item.Video, item.Stamp, item.DurationMs, token);
                if (made) Interlocked.Increment(ref run.Made);
                else Interlocked.Increment(ref run.Failed);
                report.Report(made ? item.Video : null);
            }));
        } catch (OperationCanceledException) {
            // Stopped, which has been said already.
        }

        if (_run != run) return;

        _run = null;
        _outcome = run switch {
            { Failed: 0 } => $"Made {Count(run.Made)}.",
            { Made: 0 } => $"No {_noun}s could be made. Check that ffmpeg is found, on the Paths & Tools page of the settings.",
            _ => $"Made {Count(run.Made)}. {run.Failed:N0} could not be made."
        };
        Changed?.Invoke();
        Finished?.Invoke(_outcome);
    }

    /// <summary>Gives up on those not done yet, which keep the pictures they have.</summary>
    public void Stop() {
        if (_run is not { } run) return;

        _run = null;
        _outcome = $"Stopped after {run.Made + run.Failed:N0} of {run.Total:N0}.";
        run.Stopping.Cancel();
        Changed?.Invoke();
    }

    /// <summary>Those without one come first, so that a go after one that was stopped gets further.</summary>
    private IEnumerable<(string Video, FileStamp? Stamp, int? DurationMs)> MissingFirst(IReadOnlyList<(string Video, FileStamp? Stamp, int? DurationMs)> all) =>
        all.OrderBy(item => File.Exists(previews ? store.PreviewPathOf(item.Video, item.Stamp) : store.PathOf(item.Video, item.Stamp)));

    private string Count(int made) => made == 1 ? $"1 {_noun}" : $"{made:N0} {_noun}s";

    public void Dispose() {
        Run? run = _run;
        _run = null;
        run?.Stopping.Cancel();
    }
}

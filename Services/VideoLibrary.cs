using System.Collections.Concurrent;

using AttcksMergeTool.Models;

using Microsoft.VisualBasic.FileIO;

namespace AttcksMergeTool.Services;

/// <summary>
/// The user's videos and everything known about them: their scripts, lengths, authors, tags,
/// playlists, favorites and delete flags. The library shows it and the player plays from it.
/// </summary>
/// <remarks>
/// Made, called and heard from on the UI thread. Scanning folders and reading videos happen in
/// the background, and their results are brought back to it.
/// </remarks>
public sealed class VideoLibrary : IDisposable
{
    /// <summary>How many videos are measured at once. ffprobe is mostly waiting on the disk.</summary>
    private const int DetailParallelism = 4;

    /// <summary>How many videos are hashed at once.</summary>
    private const int HashParallelism = 2;

    /// <summary>The least time between two rounds of <see cref="DetailsChanged"/>, so a large library does not flicker as it is read.</summary>
    private const int DetailsIntervalMs = 500;

    private readonly Func<AppSettings> _settings;
    private readonly Action _saveSettings;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;

    private readonly PlayerDetailsCache _cache;
    private readonly string? _indexPath;
    private readonly VideoFingerprints _fingerprints;
    private readonly ConcurrentDictionary<string, VideoDetails> _details = new(StringComparer.OrdinalIgnoreCase);
    private readonly CancellationTokenSource _closing = new();

    private List<PlayerItem> _items = [];
    private Dictionary<string, PlayerItem> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, IReadOnlyList<string>> _authors = new(StringComparer.OrdinalIgnoreCase);
    private ILookup<string, string> _tags = Array.Empty<string>().ToLookup(name => name);
    /// <summary>Each video that is a copy of another, with the one shown in its place.</summary>
    private Dictionary<string, PlayerItem> _shownFor = new(StringComparer.OrdinalIgnoreCase);
    private ILookup<string, string> _copies = Array.Empty<string>().ToLookup(path => path);
    private HashSet<string> _favorites = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _deleteFlags = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The saved listing of the folders; loaded on first use, off the UI thread.</summary>
    private LibraryIndex? _index;

    /// <summary>Sizes and times of the listed files, so the details pass need not ask the disk for them.</summary>
    private IReadOnlyDictionary<string, FileStamp>? _files;

    private int _scanGeneration;
    private CancellationTokenSource? _detailScan;
    private int _detailsRead;
    private int _detailsPending;
    private bool _disposed;

    /// <param name="settings">The live settings. Read through a function because the options dialog replaces them.</param>
    /// <param name="saveSettings">Writes the settings to disk.</param>
    public VideoLibrary(Func<AppSettings> settings, Action saveSettings)
        : this(settings, saveSettings,
            PlayerDetailsCache.Load(MergeOptions.ResolvePath(PlayerDetailsCache.DefaultFileName)),
            MergeOptions.ResolvePath(LibraryIndex.DefaultFileName),
            VideoFingerprints.Load(MergeOptions.ResolvePath(VideoFingerprints.DefaultFileName))) { }

    /// <param name="indexPath">Where the folder listing is saved, or null to keep it in memory.</param>
    public VideoLibrary(Func<AppSettings> settings, Action saveSettings, PlayerDetailsCache cache, string? indexPath, VideoFingerprints? fingerprints = null) {
        _settings = settings;
        _saveSettings = saveSettings;
        _cache = cache;
        _indexPath = indexPath;
        _fingerprints = fingerprints ?? VideoFingerprints.InMemory();
        LoadFlags();
    }

    public PlayerSettings Settings => _settings().Player;

    public IReadOnlyList<PlayerItem> Items => _items;

    /// <summary>Raised when the videos, their scripts, or how the user has sorted them changed.</summary>
    public event Action? Changed;

    /// <summary>Raised now and then while lengths, axes and authors are read.</summary>
    public event Action? DetailsChanged;

    /// <summary>Raised when <see cref="Status"/> changed.</summary>
    public event Action? StatusChanged;

    /// <summary>Something to tell the user in passing.</summary>
    public event Action<string>? Message;

    /// <summary>What is going on in the background, or null when nothing is.</summary>
    public string? Status {
        get {
            if (_scanStatus is not null) return _scanStatus;
            return _detailScan is not null && _detailsRead < _items.Count ? $"Reading {_detailsRead:N0} of {_items.Count:N0}" : null;
        }
    }

    private string? _scanStatus;

    // --- Looking things up ---

    public PlayerItem? Find(string? path) => path is null ? null : _byPath.GetValueOrDefault(path);

    public VideoDetails? DetailsOf(PlayerItem item) => _details.GetValueOrDefault(item.VideoPath);

    public FileStamp? StampOf(PlayerItem item) => _files?.GetValueOrDefault(item.VideoPath);

    public IReadOnlyList<string> AuthorsOf(PlayerItem item) => _authors.GetValueOrDefault(item.VideoPath) ?? [];

    public IEnumerable<string> TagsOf(PlayerItem item) => _tags[item.VideoPath];

    public bool IsFavorite(PlayerItem item) => _favorites.Contains(item.VideoPath);

    public bool IsFlagged(PlayerItem item) => _deleteFlags.Contains(item.VideoPath);

    /// <summary>The paths of the copies of a video that it is shown in place of.</summary>
    public IEnumerable<string> CopiesOf(PlayerItem item) => _copies[item.VideoPath];

    /// <summary>How many videos are not shown, being copies of others.</summary>
    public int CopyCount => _shownFor.Count;

    public int FlaggedCount => _deleteFlags.Count;

    /// <summary>The authors of more than one video, by name, with how many each has.</summary>
    public IReadOnlyList<(string Name, int Count)> Authors { get; private set; } = [];

    /// <summary>How many videos a category holds, whatever the filter.</summary>
    public int CountOf(LibraryCategory category) => InCategory(category).Count();

    /// <summary>
    /// The videos of <paramref name="category"/> the filter lets through, in order: a playlist's
    /// own, newest first for what was added lately, or else the order picked. Words are looked for in names, authors and tags.
    /// </summary>
    public List<PlayerItem> Query(LibraryCategory category, PlayerFilter filter) {
        List<PlayerItem> shown = [.. InCategory(category).Where(item =>
            filter.Matches(item, DetailsOf(item), IsFavorite(item), IsFlagged(item), $"{item.Name} {string.Join(' ', AuthorsOf(item))} {string.Join(' ', TagsOf(item))}"))];

        if (!HasOwnOrder(category)) filter.SortItems(shown, DetailsOf);
        else if (category.Kind == LibraryCategoryKind.RecentlyAdded) shown.Sort((a, b) => Nullable.Compare(DetailsOf(b)?.Added, DetailsOf(a)?.Added));

        return shown;
    }

    /// <summary>Whether a category is always in one order: a playlist in the user's, and what was added lately newest first.</summary>
    public static bool HasOwnOrder(LibraryCategory category) => category.Kind is LibraryCategoryKind.Playlist or LibraryCategoryKind.RecentlyAdded;

    /// <remarks>
    /// A copy is left out where the video shown for it is there too, and everywhere the user did not put it
    /// themselves. A playlist is as the user made it, and what is flagged for delete has to be seen.
    /// </remarks>
    private IEnumerable<PlayerItem> InCategory(LibraryCategory category) {
        IEnumerable<PlayerItem> all = WithCopies(category);

        switch (category.Kind) {
            case LibraryCategoryKind.Playlist or LibraryCategoryKind.FlaggedForDelete:
                return all;
            case LibraryCategoryKind.Favorites or LibraryCategoryKind.Tag or LibraryCategoryKind.Author:
                if (_shownFor.Count == 0) return all;
                List<PlayerItem> items = [.. all];
                var there = items.Select(item => item.VideoPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                // Two copies whose shown one is elsewhere stand for each other.
                return items.Where(item => !_shownFor.TryGetValue(item.VideoPath, out PlayerItem? shown) || !there.Contains(shown.VideoPath) && there.Add(shown.VideoPath));
            default:
                return all.Where(item => !_shownFor.ContainsKey(item.VideoPath));
        }
    }

    private IEnumerable<PlayerItem> WithCopies(LibraryCategory category) {
        switch (category.Kind) {
            case LibraryCategoryKind.Favorites:
                return _items.Where(IsFavorite);
            case LibraryCategoryKind.FlaggedForDelete:
                return _items.Where(IsFlagged);
            case LibraryCategoryKind.RecentlyAdded:
                DateTime since = DateTime.Now.AddDays(-LibraryCategory.RecentDays);
                return _items.Where(item => DetailsOf(item)?.Added > since);
            case LibraryCategoryKind.Playlist:
                return Settings.FindPlaylist(category.Name)?.Videos.Select(Find).OfType<PlayerItem>() ?? [];
            case LibraryCategoryKind.Tag:
                return Settings.FindTag(category.Name)?.Videos.Select(Find).OfType<PlayerItem>() ?? [];
            case LibraryCategoryKind.Author:
                return _items.Where(item => AuthorsOf(item).Contains(category.Name, StringComparer.OrdinalIgnoreCase));
            default:
                return _items;
        }
    }

    // --- Playlists, tags and flags ---

    /// <summary>Saves a change made to the playlists or tags in the settings, and tells everyone.</summary>
    public void Edited() {
        _saveSettings();
        Reindex();
        Changed?.Invoke();
    }

    /// <summary>Takes up favorites, flags, playlists and tags another part of the app changed in the settings.</summary>
    public void SettingsEdited() {
        LoadFlags();
        Edited();
    }

    public void SetFavorite(IEnumerable<PlayerItem> items, bool on) => SetFlag(_favorites, items, on);

    public void SetFlagged(IEnumerable<PlayerItem> items, bool on) => SetFlag(_deleteFlags, items, on);

    private void SetFlag(HashSet<string> flags, IEnumerable<PlayerItem> items, bool on) {
        foreach (PlayerItem item in items) {
            if (on) flags.Add(item.VideoPath);
            else flags.Remove(item.VideoPath);
        }

        SaveFlags();
        Changed?.Invoke();
    }

    private void SaveFlags() {
        Settings.Favorites = [.. _favorites];
        Settings.DeleteFlags = [.. _deleteFlags];
        _saveSettings();
    }

    private void LoadFlags() {
        _favorites = new HashSet<string>(Settings.Favorites, StringComparer.OrdinalIgnoreCase);
        _deleteFlags = new HashSet<string>(Settings.DeleteFlags, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>The videos flagged for delete that are still there. Flags on others lapse.</summary>
    public List<PlayerItem> Doomed() {
        if (_deleteFlags.RemoveWhere(path => Find(path) is not null && !File.Exists(path)) > 0) SaveFlags();

        return [.. _items.Where(item => IsFlagged(item) && File.Exists(item.VideoPath))];
    }

    public IReadOnlyList<string> ScriptsDeletedWith(PlayerItem item) => PlayerLibrary.ScriptsDeletedWith(item, Settings.Alternates);

    /// <summary>
    /// Sends videos to the Recycle Bin, with the funscripts that sit beside them. Scripts kept in
    /// the funscript folders are left alone: a library folder may be shared with other tools.
    /// Returns what could not be deleted, and why.
    /// </summary>
    public List<string> Delete(IReadOnlyList<PlayerItem> items) {
        var failures = new List<string>();

        foreach (PlayerItem item in items) {
            try {
                FileSystem.DeleteFile(item.VideoPath, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);

                foreach (string script in ScriptsDeletedWith(item)) {
                    if (File.Exists(script)) FileSystem.DeleteFile(script, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
                }
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException) {
                failures.Add($"{item.Name}: {ex.Message}");
            }
        }

        string[] gone = [.. items.Select(item => item.VideoPath).Where(path => !File.Exists(path))];

        foreach (string path in gone) {
            _deleteFlags.Remove(path);
            _favorites.Remove(path);
            Settings.ScriptChoices.Remove(path);
        }

        _items.RemoveAll(item => gone.Contains(item.VideoPath, StringComparer.OrdinalIgnoreCase));
        foreach (Playlist list in Settings.Playlists.Concat(Settings.Tags)) list.Remove(gone);

        SaveFlags();
        Reindex();
        Changed?.Invoke();

        return failures;
    }

    // --- Scripts ---

    /// <summary>Plays <paramref name="item"/> with this script from now on.</summary>
    public void PickScript(PlayerItem item, ScriptVersion version) {
        // The first is what is used anyway, so only another is worth remembering.
        if (version.Key == item.Versions[0].Key) Settings.ScriptChoices.Remove(item.VideoPath);
        else Settings.ScriptChoices[item.VideoPath] = version.Key;

        _saveSettings();
        Replace([item with { Scene = version.Scene }]);
    }

    /// <summary>
    /// Links scripts to every video of <paramref name="item"/>'s name. Returns how many were new;
    /// axis files of other scripts are not taken.
    /// </summary>
    public async Task<int> AddAlternatesAsync(PlayerItem item, IEnumerable<string> scripts) {
        List<string> added = [.. scripts.Where(script => !ScriptMatcher.IsAxisFileOfAnother(script)
            && !item.Versions.Any(version => version.IsFor(script)) && Settings.AddAlternate(item.Name, script))];
        if (added.Count == 0) return 0;

        _saveSettings();

        List<ScriptVersion> versions = await Task.Run(() => added.Select(script => new ScriptVersion(ScriptMatcher.SceneOf(script), Linked: true)).ToList());
        if (_disposed) return added.Count;

        // As they are now: a scan may have finished meanwhile, with the new links or without.
        Replace([.. Named(item.Name).Select(video => PlayerLibrary.WithVersions(video,
            [.. video.Versions, .. versions.Where(version => !video.Versions.Any(known => known.IsFor(version.Key)))], Settings))]);
        RescanIfScanning();

        return added.Count;
    }

    /// <summary>Unlinks a script. Its file is not touched.</summary>
    public void RemoveAlternate(PlayerItem item, ScriptVersion version) {
        Settings.RemoveAlternate(item.Name, version.Key);

        List<PlayerItem> videos = Named(item.Name);
        foreach (PlayerItem video in videos) {
            if (version.IsFor(Settings.ScriptChoices.GetValueOrDefault(video.VideoPath))) Settings.ScriptChoices.Remove(video.VideoPath);
        }

        _saveSettings();
        Replace([.. videos.Select(video => PlayerLibrary.WithVersions(video, [.. video.Versions.Where(known => !(known.Linked && known.IsFor(version.Key)))], Settings))]);
        RescanIfScanning();
    }

    private List<PlayerItem> Named(string name) => [.. _items.Where(item => string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))];

    /// <summary>A scan under way started from the links as they were, and would undo the change.</summary>
    private void RescanIfScanning() {
        if (_scanStatus is not null) _ = ScanAsync(full: false);
    }

    private void Replace(IReadOnlyList<PlayerItem> changed) {
        foreach (PlayerItem item in changed) {
            int index = _items.FindIndex(known => string.Equals(known.VideoPath, item.VideoPath, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) _items[index] = item;
        }

        Reindex();
        Changed?.Invoke();
        Reread(changed);
    }

    // --- Scanning ---

    /// <summary>
    /// Brings in the library saved last time straight away, then, unless turned off, looks in the
    /// background for folders that changed since.
    /// </summary>
    public async Task OpenAsync() {
        PlayerSettings settings = Settings.Clone();
        if (settings.VideoFolders.Count == 0) return;

        SetScanStatus("Loading library...");

        PlayerLibraryScan? saved;

        try {
            LibraryIndex index = await IndexAsync();
            saved = await Task.Run(() => PlayerLibrary.Read(index, settings));
        } finally {
            SetScanStatus(null);
        }

        if (_disposed) return;

        if (saved is not null) Apply(saved);

        // Never scanned, or not every folder has been: list them now.
        if (saved is null || settings.CheckForChangesOnOpen) await ScanAsync(full: false);
    }

    /// <summary>
    /// Brings the library up to date with the disk. Without <paramref name="full"/>, only folders
    /// whose date moved are listed again, which for an unchanged library is a quick look at each
    /// folder's date; with it, every folder is listed again.
    /// </summary>
    public async Task ScanAsync(bool full) {
        PlayerSettings settings = Settings.Clone();
        int generation = ++_scanGeneration;
        CancellationToken closing = _closing.Token;

        SetScanStatus(full ? "Rescanning every folder..." : _items.Count == 0 ? "Scanning..." : "Checking folders for changes...");

        try {
            LibraryIndex index = await IndexAsync();

            (PlayerLibraryScan scan, int listed) = await Task.Run(() => {
                PlayerLibraryScan result = PlayerLibrary.Refresh(index, settings, full, closing);
                int folders = index.FoldersListed;
                index.Save();
                return (result, folders);
            }, closing);

            // A later scan, such as a Rescan clicked during the check on open, has the last word.
            if (generation != _scanGeneration || _disposed) return;

            Apply(scan);

            if (scan.MissingFolders.Count > 0) {
                Message?.Invoke($"Not found: {string.Join(", ", scan.MissingFolders)}");
            } else if (full || listed > 0) {
                Message?.Invoke(full ? $"Rescanned {listed:N0} folders" : $"Updated {listed:N0} changed folder{(listed == 1 ? "" : "s")}");
            }
        } catch (OperationCanceledException) {
            // The app is closing.
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            Message?.Invoke($"Scan failed: {ex.Message}");
        } finally {
            if (generation == _scanGeneration && !_disposed) SetScanStatus(null);
        }
    }

    private void SetScanStatus(string? status) {
        _scanStatus = status;
        StatusChanged?.Invoke();
    }

    /// <summary>The saved folder index, loaded once, and loaded again if the video extensions changed in the options.</summary>
    private async Task<LibraryIndex> IndexAsync() {
        IReadOnlyCollection<string> extensions = _settings().VideoExtensions;
        if (_index is { } index && index.IsFor(extensions)) return index;

        _index = _indexPath is { } path ? await Task.Run(() => LibraryIndex.Load(path, extensions)) : LibraryIndex.InMemory(extensions);

        return _index;
    }

    /// <summary>Takes up a scan's videos, keeping what is already known about them.</summary>
    private void Apply(PlayerLibraryScan scan) {
        // With the scripts picked as they are now: one may have been picked while it ran.
        _items = [.. scan.Items.Select(item => PlayerLibrary.WithVersions(item, item.Versions, Settings))];
        _files = scan.Files;

        Reindex();
        foreach (string gone in _details.Keys.Where(path => !_byPath.ContainsKey(path)).ToList()) _details.TryRemove(gone, out _);

        Changed?.Invoke();
        StartDetailScan();
        if (Settings.HideCopies) _ = FindCopiesAsync(_items.ToList(), scan.Files);
    }

    /// <summary>
    /// Hashes the videos that could be copies, in the background, then hides those that are. Only files of
    /// one size can be the same, so few are opened, and pieces of each are enough to tell: reading a
    /// whole library would take hours.
    /// </summary>
    private async Task FindCopiesAsync(List<PlayerItem> items, IReadOnlyDictionary<string, FileStamp>? listed) {
        CancellationTokenSource finding = CancellationTokenSource.CreateLinkedTokenSource(_closing.Token);
        _copyScan?.Cancel();
        _copyScan = finding;

        try {
            int read = await Task.Run(async () => {
                List<(string Video, FileStamp Stamp)> unread = [.. items
                    .Select(item => (Video: item.VideoPath, Stamp: listed?.GetValueOrDefault(item.VideoPath)))
                    .Where(entry => entry.Stamp is { Length: > 0 })
                    .GroupBy(entry => entry.Stamp!.Length)
                    .Where(group => group.Count() > 1)
                    .SelectMany(group => group.Select(entry => (entry.Video, entry.Stamp!)))
                    .Where(entry => _fingerprints.Get(entry.Video, entry.Item2) is null)];

                await Parallel.ForEachAsync(unread, new ParallelOptions { MaxDegreeOfParallelism = HashParallelism, CancellationToken = finding.Token }, async (entry, token) => {
                    // One that cannot be read is no copy as far as can be told, and is tried again next time.
                    if (await DuplicateVideoFinder.SampleAsync(entry.Video, entry.Stamp.Length, token) is { } hash) _fingerprints.Set(entry.Video, entry.Stamp, hash);
                });

                if (unread.Count > 0) _fingerprints.Save(items.Select(item => item.VideoPath));
                return unread.Count;
            }, finding.Token);

            if (read == 0) return;

            OnUi(() => {
                if (_copyScan != finding) return;

                Dictionary<string, PlayerItem> before = _shownFor;
                IndexCopies();
                if (before.Count == _shownFor.Count && _shownFor.All(entry => before.GetValueOrDefault(entry.Key) == entry.Value)) return;

                IndexAuthors();
                Changed?.Invoke();
            });
        } catch (OperationCanceledException) {
            // A later scan does it, or the app is closing.
        } catch (Exception ex) {
            // Copies stay on show.
            CrashLog.Write("Looking for copies of videos", ex);
        }
    }

    private CancellationTokenSource? _copyScan;

    /// <summary>Rebuilds what is looked up by path, author and tag.</summary>
    private void Reindex() {
        _byPath = new Dictionary<string, PlayerItem>(_items.Count, StringComparer.OrdinalIgnoreCase);
        foreach (PlayerItem item in _items) _byPath.TryAdd(item.VideoPath, item);

        _tags = Settings.Tags.SelectMany(tag => tag.Videos.Select(video => (video, tag.Name)))
            .ToLookup(entry => entry.video, entry => entry.Name, StringComparer.OrdinalIgnoreCase);

        IndexCopies();
        IndexAuthors();
    }

    /// <summary>Works out which videos are copies, from the hashes read so far.</summary>
    private void IndexCopies() {
        var shownFor = new Dictionary<string, PlayerItem>(StringComparer.OrdinalIgnoreCase);

        if (Settings.HideCopies) {
            IEnumerable<IGrouping<(long, string), PlayerItem>> same = _items
                .Select(item => (Item: item, Stamp: StampOf(item)))
                .Select(entry => (entry.Item, entry.Stamp, Hash: entry.Stamp is null ? null : _fingerprints.Get(entry.Item.VideoPath, entry.Stamp)))
                .Where(entry => entry.Hash is not null)
                .GroupBy(entry => (entry.Stamp!.Length, entry.Hash!), entry => entry.Item)
                .Where(group => group.Count() > 1);

            foreach (IGrouping<(long, string), PlayerItem> group in same) {
                List<PlayerItem> copies = [.. DuplicateVideoFinder.BestFirst(group, Settings, item => PlayerFilter.AxisCountOf(item, DetailsOf(item)))];
                foreach (PlayerItem copy in copies.Skip(1)) shownFor[copy.VideoPath] = copies[0];
            }
        }

        _shownFor = shownFor;
        _copies = shownFor.ToLookup(entry => entry.Value.VideoPath, entry => entry.Key, StringComparer.OrdinalIgnoreCase);
    }

    private void IndexAuthors() {
        var authors = new Dictionary<string, IReadOnlyList<string>>(_items.Count, StringComparer.OrdinalIgnoreCase);
        foreach (PlayerItem item in _items) authors[item.VideoPath] = VideoAuthors.Of(item.Name, DetailsOf(item)?.Creator);

        _authors = authors;

        // Written the way most of the videos write it.
        Authors = [.. authors.SelectMany(entry => entry.Value.Where(name => !_shownFor.TryGetValue(entry.Key, out PlayerItem? shown)
                || !authors[shown.VideoPath].Contains(name, StringComparer.OrdinalIgnoreCase)))
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => (group.GroupBy(name => name).MaxBy(spelling => spelling.Count())!.Key, group.Count()))
            .OrderBy(author => author.Item1, StringComparer.CurrentCultureIgnoreCase)];
    }

    // --- Details: length, axes, author and date, read in the background ---

    private void StartDetailScan() {
        CancelDetailScan();

        var scan = new CancellationTokenSource();
        _detailScan = scan;
        _detailsRead = 0;

        List<PlayerItem> items = [.. _items];
        IReadOnlyDictionary<string, FileStamp>? listed = _files;
        IMediaProbe probe = NewProbe();

        _ = Task.Run(async () => {
            try {
                // What an earlier version of the app measured will do until it is measured again.
                foreach (PlayerItem item in items) {
                    if (_details.ContainsKey(item.VideoPath)) continue;
                    if (_cache.Get(item, PlayerDetailsCache.StampOf(item, listed), anyVersion: true) is { } known) _details[item.VideoPath] = known;
                }

                AnnounceDetails();

                await Parallel.ForEachAsync(items, new ParallelOptions { MaxDegreeOfParallelism = DetailParallelism, CancellationToken = scan.Token },
                    async (item, token) => {
                        try {
                            await ReadAsync(item, listed, probe, token);
                        } catch (Exception ex) when (ex is not OperationCanceledException) {
                            // One bad file must not stop the rest. Shown as unknown, and not cached.
                            CrashLog.Write("Reading details of a video", ex);
                            _details[item.VideoPath] = new VideoDetails(null, PlayerFilter.AxisCountOf(item, null), DateTime.MinValue);
                        }

                        Interlocked.Increment(ref _detailsRead);
                        AnnounceDetails();
                    });

                _cache.Save(items);
            } catch (OperationCanceledException) {
                // A rescan replaced this one, or the app is closing.
            }

            OnUi(() => {
                if (_detailScan == scan) {
                    _detailScan = null;
                    scan.Dispose();
                    StatusChanged?.Invoke();
                }
            });
        });
    }

    private void Reread(IReadOnlyList<PlayerItem> items) {
        IReadOnlyDictionary<string, FileStamp>? listed = _files;
        IMediaProbe probe = NewProbe();
        CancellationToken closing = _closing.Token;

        _ = Task.Run(async () => {
            try {
                foreach (PlayerItem item in items) await ReadAsync(item, listed, probe, closing);
                AnnounceDetails();
            } catch (OperationCanceledException) {
                // The app is closing.
            } catch (Exception ex) {
                // The list keeps the count it had.
                CrashLog.Write("Reading details of a video", ex);
            }
        });
    }

    private async Task ReadAsync(PlayerItem item, IReadOnlyDictionary<string, FileStamp>? listed, IMediaProbe probe, CancellationToken cancellationToken) {
        string stamp = PlayerDetailsCache.StampOf(item, listed);
        VideoDetails details = _cache.Get(item, stamp)
            ?? await PlayerDetailsCache.ReadAsync(item, probe, cancellationToken, _cache.KnownDuration(item, stamp));

        _cache.Set(item, stamp, details);
        _details[item.VideoPath] = details;
    }

    /// <summary>The chapters in the video file itself.</summary>
    public Task<IReadOnlyList<SceneMark>> ReadChaptersAsync(PlayerItem item) => Task.Run(() => NewProbe().GetChaptersAsync(item.VideoPath));

    private FFprobe NewProbe() => new(ProcessRunner.Default, MergeOptions.FromSettings(_settings()).FfprobePath);

    /// <summary>Has <see cref="DetailsChanged"/> raised soon, once for everything read until then.</summary>
    private void AnnounceDetails() {
        if (Interlocked.Exchange(ref _detailsPending, 1) == 1) return;

        _ = Task.Delay(DetailsIntervalMs).ContinueWith(_ => OnUi(() => {
            Interlocked.Exchange(ref _detailsPending, 0);
            // The one with the most axes is shown, which may only be known now.
            IndexCopies();
            IndexAuthors();
            DetailsChanged?.Invoke();
            StatusChanged?.Invoke();
        }), TaskScheduler.Default);
    }

    private void CancelDetailScan() {
        _detailScan?.Cancel();
        _detailScan = null;
    }

    private void OnUi(Action action) {
        void Run() {
            if (!_disposed) action();
        }

        if (_ui is null) Run();
        else _ui.Post(_ => Run(), null);
    }

    /// <summary>Stops what is running in the background and saves what it found.</summary>
    public void Dispose() {
        if (_disposed) return;
        _disposed = true;

        _closing.Cancel();
        CancelDetailScan();
        if (_items.Count > 0) _cache.Save(_items);
    }
}

using System.Text.Json;

namespace AttcksMergeTool.Services;

/// <summary>The size and write time a file had when its folder was last listed.</summary>
public sealed record FileStamp(long Length, long WriteTicks);

/// <summary>
/// A saved listing of the player's folders, so that opening the player does not walk a large
/// library again. Each folder is remembered with its last-write time; Windows moves that time
/// whenever a file or folder inside is added, removed or renamed. A check reads each folder's
/// time, which costs one cheap lookup, and lists again only the folders whose time moved.
/// </summary>
/// <remarks>
/// <para>
/// Only videos and funscripts are kept, so the extension list the index was built with is
/// saved too: a different list throws the index away rather than hiding files it never kept.
/// </para>
/// <para>
/// A file changed in place, such as a script saved over without a rename, leaves its folder's
/// time alone, so its <see cref="FileStamp"/> stays as it was until a full rescan. Some drives
/// formatted FAT32 or exFAT do not move folder times at all. Rescan is the cure for both.
/// </para>
/// <para>
/// The walk follows junctions and folder links, as the plain listing it replaces did, but
/// never into a folder it has already been through by another path, so a link back up the
/// tree cannot send it round forever.
/// </para>
/// </remarks>
public sealed class LibraryIndex
{
    public const string DefaultFileName = "player-library.json";

    /// <summary>Bumped when the saved form changes, so an older file is ignored instead of misread.</summary>
    private const int FormatVersion = 1;

    private static readonly JsonSerializerOptions SerializerOptions = new() { WriteIndented = false };

    private static readonly EnumerationOptions ListOptions = new() {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        // As MediaFileScanner: hidden and system files count.
        AttributesToSkip = 0
    };

    private readonly object _gate = new();
    private readonly HashSet<string> _extensions;
    private Dictionary<string, Folder> _folders;

    private LibraryIndex(Dictionary<string, Folder> folders, HashSet<string> extensions, string? path) {
        _folders = folders;
        _extensions = extensions;
        FilePath = path;
    }

    /// <summary>One listed folder. Public, with setters, for the JSON serializer only.</summary>
    public sealed class Folder
    {
        /// <summary>The folder's last-write time when listed, or 0 when listing it failed and it must be tried again.</summary>
        public long WriteTicks { get; set; }

        /// <summary>The names of the folders inside it.</summary>
        public List<string> Folders { get; set; } = [];

        /// <summary>Of <see cref="Folders"/>, those that are links, and the full path each leads to.</summary>
        public Dictionary<string, string> Links { get; set; } = [];

        /// <summary>The videos and funscripts in it, by file name.</summary>
        public Dictionary<string, FileStamp> Files { get; set; } = [];
    }

    private sealed class Saved
    {
        public int Version { get; set; }
        public List<string> Extensions { get; set; } = [];
        public Dictionary<string, Folder> Folders { get; set; } = [];
    }

    /// <summary>Where the index is saved, or null for one kept only in memory.</summary>
    public string? FilePath { get; }

    /// <summary>How many folders the last <see cref="Refresh"/> had to list.</summary>
    public int FoldersListed { get; private set; }

    /// <param name="videoExtensions">Lowercase and dot-prefixed, as the settings keep them. Null for the defaults.</param>
    public static LibraryIndex InMemory(IEnumerable<string>? videoExtensions = null) =>
        new(NewFolders(), ExtensionsOf(videoExtensions), null);

    /// <summary>
    /// The index saved at <paramref name="path"/>, or an empty one when there is none, it cannot
    /// be read, or it was built for other extensions.
    /// </summary>
    public static LibraryIndex Load(string path, IEnumerable<string>? videoExtensions = null) {
        HashSet<string> extensions = ExtensionsOf(videoExtensions);
        Dictionary<string, Folder> folders = NewFolders();

        try {
            if (File.Exists(path)
                && JsonSerializer.Deserialize<Saved>(File.ReadAllText(path), SerializerOptions) is { Version: FormatVersion } saved
                && extensions.SetEquals(saved.Extensions)) {
                foreach ((string folder, Folder entry) in saved.Folders) {
                    folders[folder] = entry;
                    entry.Files = new Dictionary<string, FileStamp>(entry.Files, StringComparer.OrdinalIgnoreCase);
                    entry.Links = new Dictionary<string, string>(entry.Links, StringComparer.OrdinalIgnoreCase);
                }
            }
        } catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException or NotSupportedException) {
            // The index is a shortcut; without it the next refresh lists everything.
        }

        return new LibraryIndex(folders, extensions, path);
    }

    /// <summary>Whether the index keeps the files of exactly these video extensions.</summary>
    public bool IsFor(IEnumerable<string>? videoExtensions) => _extensions.SetEquals(ExtensionsOf(videoExtensions));

    /// <summary>Whether <paramref name="root"/> has been listed, so <see cref="Read"/> can answer for it.</summary>
    public bool Covers(string root) {
        lock (_gate) return _folders.ContainsKey(Normalize(root));
    }

    /// <summary>
    /// The videos and funscripts under <paramref name="root"/> as last listed, without touching
    /// the disk. A root never listed gives nothing.
    /// </summary>
    public Dictionary<string, FileStamp> Read(string root, bool recursive) {
        var files = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);

        lock (_gate) {
            Walk(Normalize(root), recursive, refresh: false, full: false, files);
        }

        return files;
    }

    /// <summary>
    /// Brings <paramref name="roots"/> up to date with the disk and forgets every folder not under
    /// one of them. With <paramref name="full"/>, every folder is listed again whatever its time.
    /// </summary>
    /// <returns>The roots that do not exist. Their folders are kept, for a drive that is only unplugged.</returns>
    public List<string> Refresh(IEnumerable<string> roots, bool recursive, bool full = false, CancellationToken cancellationToken = default) {
        var missing = new List<string>();

        lock (_gate) {
            FoldersListed = 0;

            Dictionary<string, Folder> before = _folders;
            Dictionary<string, Folder> kept = NewFolders();

            foreach (string root in roots.Select(Normalize).Distinct(StringComparer.OrdinalIgnoreCase)) {
                if (!Directory.Exists(root)) {
                    missing.Add(root);

                    // Keep what was known about it, for when it comes back.
                    foreach ((string path, Folder folder) in before.Where(entry => IsAtOrUnder(entry.Key, root))) kept[path] = folder;
                    continue;
                }

                // The walk reads and updates _folders; afterwards only the folders it reached are kept.
                var reached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Walk(root, recursive, refresh: true, full, files: null, reached, cancellationToken);

                foreach (string path in reached) kept[path] = _folders[path];
            }

            _folders = kept;
        }

        return missing;
    }

    /// <summary>Writes the index, replacing the saved one only once the new one is complete.</summary>
    public void Save() {
        if (FilePath is null) return;

        string json;

        lock (_gate) {
            json = JsonSerializer.Serialize(new Saved {
                Version = FormatVersion,
                Extensions = [.. _extensions.Order(StringComparer.Ordinal)],
                Folders = _folders
            }, SerializerOptions);
        }

        string temporary = FilePath + ".tmp";

        try {
            File.WriteAllText(temporary, json);
            File.Move(temporary, FilePath, overwrite: true);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Next time lists the folders again; nothing is lost but time.
        }
    }

    /// <summary>
    /// Goes through the tree under <paramref name="root"/>: listing folders that changed when
    /// <paramref name="refresh"/> is set, and collecting their files into <paramref name="files"/>
    /// when given.
    /// </summary>
    private void Walk(string root, bool recursive, bool refresh, bool full, Dictionary<string, FileStamp>? files,
        HashSet<string>? reached = null, CancellationToken cancellationToken = default) {
        // Where each folder really is, so a folder reached again through a link is not walked twice.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<(string Path, string RealPath)>();
        pending.Push((root, root));

        while (pending.Count > 0) {
            cancellationToken.ThrowIfCancellationRequested();

            (string path, string realPath) = pending.Pop();
            if (!seen.Add(realPath)) continue;

            Folder? folder = refresh ? Update(path, full) : _folders.GetValueOrDefault(path);
            if (folder is null) continue;

            reached?.Add(path);

            if (files is not null) {
                foreach ((string name, FileStamp stamp) in folder.Files) files[Path.Combine(path, name)] = stamp;
            }

            if (!recursive) continue;

            foreach (string name in folder.Folders) {
                string real = folder.Links.TryGetValue(name, out string? target) ? target : Path.Combine(realPath, name);
                pending.Push((Path.Combine(path, name), Normalize(real)));
            }
        }
    }

    /// <summary>The folder at <paramref name="path"/>, listed again if its time moved, or null if it has gone.</summary>
    private Folder? Update(string path, bool full) {
        DateTime written;

        try {
            // One call per folder, which over a network share is one round trip: a missing
            // folder comes back as the earliest time Windows has rather than as an error.
            written = Directory.GetLastWriteTimeUtc(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return _folders.GetValueOrDefault(path);
        }

        if (written == DateTime.FromFileTimeUtc(0)) return null;

        if (!full && _folders.TryGetValue(path, out Folder? known) && known.WriteTicks == written.Ticks && known.WriteTicks != 0) return known;

        // The time is read before listing: a change made during the listing moves it again, so
        // the next check lists the folder once more rather than trusting a half-old listing.
        Folder listed = List(path, written.Ticks);
        _folders[path] = listed;
        FoldersListed++;

        return listed;
    }

    private Folder List(string path, long writeTicks) {
        var folder = new Folder {
            WriteTicks = writeTicks,
            Files = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase),
            Links = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        };

        try {
            foreach (FileSystemInfo entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", ListOptions)) {
                if (entry is DirectoryInfo directory) {
                    if (directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) {
                        // A link that leads nowhere is left out, as the plain listing did.
                        if (LinkTarget(directory) is not { } target) continue;
                        folder.Links[directory.Name] = target;
                    }

                    folder.Folders.Add(directory.Name);
                } else if (entry is FileInfo file && IsWanted(file.Name)) {
                    folder.Files[file.Name] = new FileStamp(file.Length, file.LastWriteTimeUtc.Ticks);
                }
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Try it again next time rather than remembering it as empty.
            folder.WriteTicks = 0;
        }

        return folder;
    }

    private static string? LinkTarget(DirectoryInfo link) {
        try {
            FileSystemInfo? target = link.ResolveLinkTarget(returnFinalTarget: true);
            return target is { Exists: true } ? Normalize(target.FullName) : null;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    private bool IsWanted(string name) {
        string extension = Path.GetExtension(name).ToLowerInvariant();
        return extension == MediaFileScanner.FunscriptExtension || _extensions.Contains(extension);
    }

    private static HashSet<string> ExtensionsOf(IEnumerable<string>? videoExtensions) =>
        new(videoExtensions ?? MediaFileScanner.VideoExtensions, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<string, Folder> NewFolders() => new(StringComparer.OrdinalIgnoreCase);

    private static string Normalize(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    private static bool IsAtOrUnder(string path, string root) =>
        path.Equals(root, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}

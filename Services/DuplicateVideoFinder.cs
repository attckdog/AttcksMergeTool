using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>Videos that are the same file under different names or in different folders, the best one to keep first.</summary>
public sealed record DuplicateGroup(IReadOnlyList<PlayerItem> Videos, long Bytes)
{
    /// <summary>What each script file of the group holds, by path; see <see cref="DuplicateVideoFinder"/>.</summary>
    internal IReadOnlyDictionary<string, string> Contents { get; init; } = new Dictionary<string, string>();

    /// <summary>Scripts videos outside the group use as well, which have to stay where they are.</summary>
    internal IReadOnlySet<string> Shared { get; init; } = new HashSet<string>();
}

/// <summary>One copy to remove, and what becomes of its scripts.</summary>
/// <param name="Alternates">Main scripts the kept video has no equal of, to be linked to it. They stay where they are.</param>
/// <param name="Scripts">Script files beside the copy that the kept video has already, which go with it.</param>
/// <param name="Problem">Why it cannot be removed, or null.</param>
public sealed record DuplicateCandidate(
    DuplicateGroup Group, PlayerItem Keep, PlayerItem Remove, IReadOnlyList<string> Alternates, IReadOnlyList<string> Scripts,
    IReadOnlyList<string> Warnings, string? Holding, string? Problem);

public sealed record DuplicatePlan(IReadOnlyList<DuplicateGroup> Groups, IReadOnlyList<string> MissingFolders);

/// <summary>
/// Finds videos that are byte for byte the same, and removes the extra copies without losing the
/// scripts, playlists and tags that go with them.
/// </summary>
/// <remarks>
/// Only identical files count. Two that merely look alike are often meant to differ, such as with
/// and without subtitles. A removed copy is moved to a folder beside the library, not deleted:
/// a network drive has no Recycle Bin.
/// </remarks>
public static class DuplicateVideoFinder
{
    public const string HoldingFolderName = "Removed Duplicates";

    private const int SampleBytes = 1 << 20;
    private const int Readers = 4;

    // --- Finding ---

    /// <param name="player">Where alternates, favorites, playlists and tags are kept.</param>
    public static async Task<DuplicatePlan> FindAsync(
        ScriptNameFixSettings settings, PlayerSettings player, IReadOnlyCollection<string>? videoExtensions = null, CancellationToken cancellationToken = default) {
        (PlayerLibraryScan scan, Func<string, bool> skipped) = ScriptNameFixer.Scan(settings, videoExtensions, cancellationToken, player.Alternates);

        // Only those of one size can be the same, which leaves few to open.
        List<(PlayerItem Item, long Bytes)> sameSize = [.. scan.Items
            .Where(item => !skipped(item.VideoPath))
            .Select(item => (item, scan.Files?.GetValueOrDefault(item.VideoPath)?.Length ?? 0))
            .Where(entry => entry.Item2 > 0)
            .GroupBy(entry => entry.Item2)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group)];

        var samples = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parallel = new ParallelOptions { MaxDegreeOfParallelism = Readers, CancellationToken = cancellationToken };

        await Parallel.ForEachAsync(sameSize, parallel, async (entry, token) => {
            // One that cannot be read is no duplicate as far as can be told.
            samples[entry.Item.VideoPath] = await SampleAsync(entry.Item.VideoPath, entry.Bytes, token) ?? entry.Item.VideoPath;
        });

        List<List<(PlayerItem Item, long Bytes)>> same = [.. sameSize.GroupBy(entry => (entry.Bytes, samples[entry.Item.VideoPath])).Where(group => group.Count() > 1).Select(group => group.ToList())];
        ILookup<string, string> users = scan.Items.SelectMany(item => item.Versions.SelectMany(FilesOf).Select(file => (File: file, item.VideoPath)))
            .ToLookup(entry => entry.File, entry => entry.VideoPath, StringComparer.OrdinalIgnoreCase);

        var groups = new ConcurrentBag<DuplicateGroup>();

        await Parallel.ForEachAsync(same, parallel, async (group, token) => {
            var contents = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var axes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach ((PlayerItem item, _) in group) {
                foreach (string file in item.Versions.SelectMany(FilesOf)) {
                    if (!contents.ContainsKey(file)) contents[file] = await ContentOfAsync(file, token);
                }

                axes[item.VideoPath] = item.Scene is { } scene ? (await ScriptAnalysis.LoadAsync(scene, token)).Tracks.Count : 0;
            }

            var paths = group.Select(entry => entry.Item.VideoPath).ToHashSet(StringComparer.OrdinalIgnoreCase);

            groups.Add(new DuplicateGroup(
                [.. BestFirst(group.Select(entry => entry.Item), player, item => axes[item.VideoPath])],
                group[0].Bytes) {
                Contents = contents,
                Shared = contents.Keys.Where(file => users[file].Any(user => !paths.Contains(user))).ToHashSet(StringComparer.OrdinalIgnoreCase)
            });
        });

        return new DuplicatePlan([.. groups.OrderBy(group => group.Videos[0].Name, StringComparer.OrdinalIgnoreCase).ThenBy(group => group.Videos[0].VideoPath, StringComparer.OrdinalIgnoreCase)], scan.MissingFolders);
    }

    /// <summary>Copies of one video, the one to keep first. The library shows that one too.</summary>
    internal static IEnumerable<PlayerItem> BestFirst(IEnumerable<PlayerItem> copies, PlayerSettings player, Func<PlayerItem, int> axesOf) =>
        copies.OrderBy(item => Has(player.DeleteFlags, item.VideoPath))
            .ThenByDescending(axesOf)
            .ThenByDescending(item => Uses(player, item.VideoPath))
            .ThenBy(item => item.VideoPath.Count(letter => letter == Path.DirectorySeparatorChar))
            // What a copy adds to the name, such as " (1)", makes it longer.
            .ThenBy(item => item.Name.Length)
            .ThenBy(item => item.VideoPath, StringComparer.OrdinalIgnoreCase);

    private static int Uses(PlayerSettings player, string video) =>
        player.Playlists.Concat(player.Tags).Count(list => list.Contains(video)) + (Has(player.Favorites, video) ? 1 : 0);

    private static bool Has(IEnumerable<string> paths, string path) => paths.Contains(path, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What removing <paramref name="remove"/> comes to, with <paramref name="keep"/> kept. Worked out for
    /// those really chosen, as a script two of them share need be linked only once, but must be once.
    /// </summary>
    /// <param name="libraryFolders">Every folder videos and scripts are looked for in, which the removed ones have to be out of.</param>
    public static IReadOnlyList<DuplicateCandidate> Plan(DuplicateGroup group, PlayerItem keep, IEnumerable<PlayerItem> remove, PlayerSettings player, IReadOnlyCollection<string> libraryFolders) {
        List<Dictionary<string, string>> known = [.. keep.Versions.Select(version => PartsOf(version, group))];
        var candidates = new List<DuplicateCandidate>();

        foreach (PlayerItem item in remove) {
            var alternates = new List<string>();
            var scripts = new List<string>();
            var warnings = new List<string>();
            HashSet<string> beside = PlayerLibrary.ScriptsDeletedWith(item, player.Alternates).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (ScriptVersion version in item.Versions) {
                // The very same file, for two videos of one name.
                if (keep.Versions.Any(own => own.IsFor(version.Key))) continue;

                Dictionary<string, string> parts = PartsOf(version, group);

                if (known.Any(own => parts.All(part => own.GetValueOrDefault(part.Key) == part.Value))) {
                    scripts.AddRange(FilesOf(version).Where(file => beside.Contains(file) && !group.Shared.Contains(file)));
                } else if (version.Scene.MainScriptPath is { } main) {
                    alternates.Add(main);
                    known.Add(parts);
                } else {
                    warnings.Add($"Its axis files have no main script, so they cannot be added to the other video. They stay where they are: {version.Key}");
                }
            }

            string? holding = HoldingFolderFor(item.VideoPath, libraryFolders);

            candidates.Add(new DuplicateCandidate(group, keep, item, alternates, scripts, warnings, holding,
                holding is null ? "The whole drive is a library folder, so there is nowhere outside it to move this to" : null));
        }

        // A file is spare only when nothing that stays needs it: the kept video, a copy left alone, or a
        // new alternate. Videos of one name share their scripts, so two copies can both list a file.
        List<PlayerItem> removed = [.. candidates.Select(candidate => candidate.Remove)];
        HashSet<string> linked = candidates.SelectMany(candidate => candidate.Alternates).ToHashSet(StringComparer.OrdinalIgnoreCase);
        HashSet<string> needed = group.Videos.Where(video => !removed.Contains(video)).SelectMany(video => video.Versions)
            .Concat(removed.SelectMany(video => video.Versions).Where(version => linked.Contains(version.Key)))
            .SelectMany(FilesOf).ToHashSet(StringComparer.OrdinalIgnoreCase);

        return [.. candidates.Select(candidate => candidate with { Scripts = [.. candidate.Scripts.Where(needed.Add)] })];
    }

    /// <summary>A version's files by the axis each is for, with what is in them. The main script's is empty.</summary>
    private static Dictionary<string, string> PartsOf(ScriptVersion version, DuplicateGroup group) {
        var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (version.Scene.MainScriptPath is { } main) parts[string.Empty] = group.Contents.GetValueOrDefault(main, main);
        foreach (string sibling in version.Scene.SiblingScriptPaths) parts[SceneScriptIndex.AxisAliasOf(version.Scene, sibling)] = group.Contents.GetValueOrDefault(sibling, sibling);

        return parts;
    }

    private static IEnumerable<string> FilesOf(ScriptVersion version) => version.Scene.SiblingScriptPaths.Prepend(version.Scene.MainScriptPath).OfType<string>();

    /// <summary>
    /// What a script does, as a fingerprint: its movement and its chapters. Two saved by different
    /// tools can differ as files and still be the same script.
    /// </summary>
    private static async Task<string> ContentOfAsync(string path, CancellationToken cancellationToken) {
        try {
            Funscript script = await ScriptReader.ReadAsync(path, cancellationToken);
            var text = new StringBuilder(script.Inverted ? "inverted" : string.Empty);

            void Add(string axis, List<ActionPoint>? actions) {
                text.Append('|').Append(axis);
                foreach (ActionPoint action in (actions ?? []).OrderBy(action => action.At)) text.Append(' ').Append(action.At).Append(',').Append(action.Pos);
            }

            Add(string.Empty, script.Actions);
            foreach (FunscriptAxis axis in (script.Axes ?? []).OrderBy(axis => axis.Id, StringComparer.OrdinalIgnoreCase)) Add(FunscriptAxisMap.Resolve(axis.Id, axis.Id), axis.Actions);
            foreach (SceneMark mark in SceneMarks.Of(script)) text.Append('|').Append(mark);

            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) {
            // Like no other, so it is never taken for a copy.
            return path;
        }
    }

    /// <summary>A hash of pieces from along the file, or null when it cannot be read. The whole is compared before one is removed.</summary>
    internal static async Task<string?> SampleAsync(string path, long bytes, CancellationToken cancellationToken) {
        try {
            using FileStream file = Open(path);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[SampleBytes];

            foreach (long start in new[] { 0, bytes / 3, bytes * 2 / 3, bytes - SampleBytes }) {
                file.Position = Math.Max(0, start);
                hash.AppendData(buffer, 0, await file.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken));
            }

            return Convert.ToHexString(hash.GetHashAndReset());
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, useAsync: true);

    /// <summary>
    /// The folder on the video's own drive that removed videos go to: beside the library folder it is in
    /// rather than inside it, where they would be found again. Null when the library is the whole drive.
    /// </summary>
    public static string? HoldingFolderFor(string video, IReadOnlyCollection<string> libraryFolders) {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(video));
        while (folder is not null && IsInside(folder, libraryFolders)) folder = Path.GetDirectoryName(folder);

        return folder is null ? null : Path.Combine(folder, HoldingFolderName);
    }

    /// <summary>Whether <paramref name="folder"/> is one of <paramref name="roots"/> or under one, however they are written.</summary>
    public static bool IsInside(string folder, IEnumerable<string> roots) {
        string path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

        return roots.Where(root => !string.IsNullOrWhiteSpace(root)).Select(root => Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)))
            .Any(root => string.Equals(root, path, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    }

    // --- Removing ---

    /// <summary>
    /// Moves the copy, and the scripts that go with it, out of the library, once every byte of it has been
    /// compared with the one kept. All of it moves or none.
    /// </summary>
    /// <exception cref="IOException">It was not removed; the message says why.</exception>
    public static async Task RemoveAsync(DuplicateCandidate candidate, string run, int number, CancellationToken cancellationToken = default) {
        if (candidate.Holding is null) throw new IOException(candidate.Problem);
        if (!await SameAsync(candidate.Keep.VideoPath, candidate.Remove.VideoPath, cancellationToken)) throw new IOException("the two videos are not the same all the way through");

        // A folder each, as videos from different folders can share a name.
        string folder = Path.Combine(candidate.Holding, Path.GetFileName(run), number.ToString("000", System.Globalization.CultureInfo.InvariantCulture));
        List<(string From, string To)> moves = [.. candidate.Scripts.Prepend(candidate.Remove.VideoPath).Select(path => (path, Path.Combine(folder, Path.GetFileName(path))))];

        // Recorded first: without a record of where they went, nothing moves.
        Directory.CreateDirectory(folder);
        OperationHistory.LogDuplicate(run, number, [.. moves.Select(move => (OperationHistory.MovedFile, move.From, move.To))]);

        var done = new List<(string From, string To)>();

        try {
            foreach ((string from, string to) in moves) {
                File.Move(from, to);
                done.Add((from, to));
            }

            // One file reached by two paths, such as a mapped drive and the share it is of.
            if (!File.Exists(candidate.Keep.VideoPath)) throw new IOException("both names lead to the very same file");
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            foreach ((string from, string to) in Enumerable.Reverse(done)) File.Move(to, from);
            OperationHistory.MarkUndone(run, number);
            OperationHistory.RemoveEmpty(folder);
            throw ex as IOException ?? new IOException(ex.Message, ex);
        }
    }

    /// <summary>
    /// Has the kept video take the removed one's place: in the favorites, playlists and tags, and with
    /// its other scripts. Records it for <see cref="OperationHistory"/>.
    /// </summary>
    public static void TakeOver(DuplicateCandidate candidate, PlayerSettings player, string run, int number) {
        string keep = candidate.Keep.VideoPath, gone = candidate.Remove.VideoPath;
        var changes = new List<(string What, string From, string To)> { (OperationHistory.KeptVideo, gone, keep) };

        foreach (string script in candidate.Alternates) {
            if (player.AddAlternate(candidate.Keep.Name, script)) changes.Add((OperationHistory.AlternateAction, candidate.Keep.Name, script));
        }

        void Swap(List<string> videos, string what, string name) {
            int index = videos.FindIndex(path => string.Equals(path, gone, StringComparison.OrdinalIgnoreCase));
            if (index < 0) return;

            bool both = Has(videos, keep);
            if (both) videos.RemoveAt(index);
            else videos[index] = keep;

            changes.Add((what, name, both ? OperationHistory.TakenOut : OperationHistory.Replaced));
        }

        foreach (Playlist playlist in player.Playlists) Swap(playlist.Videos, OperationHistory.InPlaylist, playlist.Name);
        foreach (Playlist tag in player.Tags) Swap(tag.Videos, OperationHistory.InTag, tag.Name);
        Swap(player.Favorites, OperationHistory.InFavorites, string.Empty);

        // The wish to be rid of it has been met, and does not pass to the one kept.
        if (player.DeleteFlags.RemoveAll(path => string.Equals(path, gone, StringComparison.OrdinalIgnoreCase)) > 0) changes.Add((OperationHistory.FlaggedForDelete, string.Empty, OperationHistory.TakenOut));

        OperationHistory.LogDuplicate(run, number, changes);
    }

    private static async Task<bool> SameAsync(string a, string b, CancellationToken cancellationToken) {
        using FileStream first = Open(a), second = Open(b);
        if (first.Length != second.Length) return false;

        const int Block = 1 << 22;
        byte[] one = new byte[Block], two = new byte[Block];

        while (true) {
            Task<int> reading = first.ReadAtLeastAsync(one, Block, throwOnEndOfStream: false, cancellationToken).AsTask();
            int other = await second.ReadAtLeastAsync(two, Block, throwOnEndOfStream: false, cancellationToken);
            int read = await reading;

            if (read != other || !one.AsSpan(0, read).SequenceEqual(two.AsSpan(0, other))) return false;
            if (read < Block) return true;
        }
    }
}

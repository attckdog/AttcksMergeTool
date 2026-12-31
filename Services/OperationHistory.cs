using System.Globalization;
using System.Text;

using AttcksMergeTool.Models;

using Microsoft.VisualBasic.FileIO;

namespace AttcksMergeTool.Services;

public enum OperationKind
{
    MergeAxes,
    Rename,
    AddAlternates,
    RemoveDuplicates
}

/// <summary>One script a bulk operation changed, with the axis files that went with it.</summary>
/// <param name="Number">Which of the run's changes it is, from 1.</param>
/// <param name="Files">
/// For a merge, each original and its backup, the main script first. For a rename or copy, the old
/// name and the new. For an alternate, the video's name and the script. For a duplicate, where each
/// file was and is now, the video first.
/// </param>
public sealed record OperationItem(int Number, string Action, DateTime Time, IReadOnlyList<(string From, string To)> Files, bool Undone)
{
    /// <summary>For a duplicate, what else changed: the video kept, scripts linked to it, and playlists and tags it took over.</summary>
    public IReadOnlyList<(string What, string From, string To)> Changes { get; init; } = [];

    public string Name => Path.GetFileNameWithoutExtension(Action == OperationHistory.AlternateAction ? Files[0].To : Files[0].From);
}

/// <summary>One use of Merge Checked, Rename Checked, Add Checked or Remove Checked.</summary>
public sealed record OperationRun(string Folder, OperationKind Kind, DateTime Time, IReadOnlyList<OperationItem> Items)
{
    public int UndoneCount => Items.Count(item => item.Undone);
}

public sealed record UndoResult(int Undone, IReadOnlyList<string> Failures);

/// <summary>
/// What Bulk Operations has done, and how to undo it. Each run has a folder of its own with a
/// CSV of its changes and, for a merge, the files as they were.
/// </summary>
/// <remarks>
/// Kept in the user's application data rather than beside the app, where replacing or
/// rebuilding the app could delete the only copies of merged scripts.
/// </remarks>
public static class OperationHistory
{
    public const string MergeLog = ScriptAxisMerger.LogFileName;
    public const string RenameLog = "renames.csv";
    public const string AlternateLog = "alternates.csv";
    public const string DuplicateLog = "duplicates.csv";
    public const string UndoneLog = "undone.csv";

    public const string MergeAction = "Merge";
    public const string RenameAction = "Rename";
    public const string CopyAction = "Copy";
    public const string AlternateAction = "Alternate";
    public const string DuplicateAction = "Duplicate";

    // What a line of the duplicates log records.
    internal const string MovedFile = "Moved";
    internal const string KeptVideo = "Kept";
    internal const string InPlaylist = "Playlist";
    internal const string InTag = "Tag";
    internal const string InFavorites = "Favorite";
    internal const string FlaggedForDelete = "Flag";

    /// <summary>The kept video took the removed one's place in a list, or was in it already.</summary>
    internal const string Replaced = "Replaced";
    internal const string TakenOut = "Taken out";

    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    /// <summary>
    /// How long after it was logged a merged script may have been written. Later than that,
    /// something else has changed it. Generous, as a network drive's clock can be a little off.
    /// </summary>
    private static readonly TimeSpan WriteTolerance = TimeSpan.FromMinutes(1);

    /// <summary>Settable so that a check of the app does not write to the user's own history.</summary>
    public static string DefaultRoot { get; internal set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AttcksMergeTool", "History");

    // --- Writing ---

    /// <summary>A folder name for a new run. It is made only once there is something to put in it.</summary>
    public static string NewRun(string root) {
        for (DateTime time = DateTime.Now; ; time = time.AddMilliseconds(1)) {
            string folder = Path.Combine(root, time.ToString("yyyy-MM-dd HH-mm-ss-fff", CultureInfo.InvariantCulture));
            if (!Directory.Exists(folder)) return folder;
        }
    }

    internal static void LogRename(string run, int number, bool copy, IEnumerable<(string From, string To)> files) =>
        Append(Path.Combine(run, RenameLog), "Time,Number,Action,From,To",
            files.Select(file => new[] { number.ToString(CultureInfo.InvariantCulture), copy ? CopyAction : RenameAction, file.From, file.To }));

    public static void LogAlternates(string run, IEnumerable<ScriptAlternate> alternates) =>
        Append(Path.Combine(run, AlternateLog), "Time,Video,Script", alternates.Select(alternate => new[] { alternate.Video, alternate.Script }));

    internal static void LogDuplicate(string run, int number, IEnumerable<(string What, string From, string To)> lines) =>
        Append(Path.Combine(run, DuplicateLog), "Time,Number,What,From,To",
            lines.Select(line => new[] { number.ToString(CultureInfo.InvariantCulture), line.What, line.From, line.To }));

    internal static void MarkUndone(string run, int number) =>
        Append(Path.Combine(run, UndoneLog), "Time,Number", [[number.ToString(CultureInfo.InvariantCulture)]]);

    private static void Append(string path, string header, IEnumerable<string[]> rows) {
        string time = DateTime.Now.ToString(TimeFormat, CultureInfo.InvariantCulture);
        var text = new StringBuilder();

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path)) text.AppendLine(header);
        foreach (string[] row in rows) text.AppendLine(string.Join(',', row.Prepend(time).Select(ScriptNameFixer.Csv)));

        File.AppendAllText(path, text.ToString(), Encoding.UTF8);
    }

    // --- Reading ---

    /// <summary>Every run, the latest first. A folder that cannot be read is left out.</summary>
    public static IReadOnlyList<OperationRun> Load(string root) {
        if (!Directory.Exists(root)) return [];

        return [.. Directory.EnumerateDirectories(root).Select(TryRead).OfType<OperationRun>()
            .OrderByDescending(run => run.Time).ThenByDescending(run => run.Folder, StringComparer.Ordinal)];
    }

    private static OperationRun? TryRead(string folder) {
        try {
            HashSet<int> undone = [.. Rows(Path.Combine(folder, UndoneLog), 2).Select(row => Number(row[1]))];
            List<OperationItem> items;
            OperationKind kind;

            if (File.Exists(Path.Combine(folder, MergeLog))) {
                kind = OperationKind.MergeAxes;

                // The backup is found by its place in this folder: the path logged is where the
                // folder was at the time, and it may have been moved since.
                items = [.. Rows(Path.Combine(folder, MergeLog), 3)
                    .Select(row => (Time: Time(row[0]), From: row[1], Set: Path.GetFileName(Path.GetDirectoryName(row[2])) ?? string.Empty, File: Path.GetFileName(row[2])))
                    .GroupBy(row => row.Set)
                    .Select(set => new OperationItem(Number(set.Key), MergeAction, set.First().Time,
                        [.. set.Select(row => (row.From, Path.Combine(folder, set.Key, row.File)))], undone.Contains(Number(set.Key))))];
            } else if (File.Exists(Path.Combine(folder, RenameLog))) {
                kind = OperationKind.Rename;
                items = [.. Rows(Path.Combine(folder, RenameLog), 5)
                    .GroupBy(row => Number(row[1]))
                    .Select(set => new OperationItem(set.Key, set.First()[2], Time(set.First()[0]), [.. set.Select(row => (row[3], row[4]))], undone.Contains(set.Key)))];
            } else if (File.Exists(Path.Combine(folder, AlternateLog))) {
                kind = OperationKind.AddAlternates;
                items = [.. Rows(Path.Combine(folder, AlternateLog), 3)
                    .Select((row, i) => new OperationItem(i + 1, AlternateAction, Time(row[0]), [(row[1], row[2])], undone.Contains(i + 1)))];
            } else if (File.Exists(Path.Combine(folder, DuplicateLog))) {
                kind = OperationKind.RemoveDuplicates;
                items = [.. Rows(Path.Combine(folder, DuplicateLog), 5)
                    .GroupBy(row => Number(row[1]))
                    .Where(set => set.Any(row => row[2] == MovedFile))
                    .Select(set => new OperationItem(set.Key, DuplicateAction, Time(set.First()[0]), [.. set.Where(row => row[2] == MovedFile).Select(row => (row[3], row[4]))], undone.Contains(set.Key)) {
                        Changes = [.. set.Where(row => row[2] != MovedFile).Select(row => (row[2], row[3], row[4]))]
                    })];
            } else {
                return null;
            }

            return items.Count == 0 ? null : new OperationRun(folder, kind, items[0].Time, items);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or MalformedLineException or FormatException or ArgumentException) {
            CrashLog.Write($"Reading the history in {folder}", ex);
            return null;
        }
    }

    private static List<string[]> Rows(string path, int columns) {
        var rows = new List<string[]>();
        if (!File.Exists(path)) return rows;

        using var parser = new TextFieldParser(path, Encoding.UTF8) { TextFieldType = FieldType.Delimited, Delimiters = [","], HasFieldsEnclosedInQuotes = true, TrimWhiteSpace = false };
        parser.ReadFields();

        while (parser.ReadFields() is { } row) {
            if (row.Length >= columns) rows.Add(row);
        }

        return rows;
    }

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static DateTime Time(string text) => DateTime.ParseExact(text, TimeFormat, CultureInfo.InvariantCulture);

    // --- Undoing ---

    /// <summary>
    /// Why <paramref name="item"/> cannot be undone as things are now, or null when it can. An undo
    /// never replaces a file that has changed since.
    /// </summary>
    public static string? ProblemOf(OperationItem item, PlayerSettings player) {
        if (item.Undone) return "Already undone";

        switch (item.Action) {
            case MergeAction:
                string main = item.Files[0].From;
                if (item.Files.FirstOrDefault(file => !File.Exists(file.To)).To is { } lost) return $"The backup is missing: {Path.GetFileName(lost)}";
                if (!File.Exists(main)) return "The script has been moved, renamed or deleted since";
                if (item.Files.Skip(1).FirstOrDefault(file => File.Exists(file.From)).From is { } back) return $"There is a {Path.GetFileName(back)} again";
                if (File.GetLastWriteTime(main) > item.Time + WriteTolerance) return "The script has been changed since";
                return null;

            case RenameAction:
                if (item.Files.Any(file => !File.Exists(file.To))) return "The script has been moved, renamed or deleted since";
                if (item.Files.FirstOrDefault(file => File.Exists(file.From)).From is { } taken) return $"There is a {Path.GetFileName(taken)} again";
                return null;

            case DuplicateAction:
                if (item.Files.FirstOrDefault(file => !File.Exists(file.To)).To is { } deleted) return $"The removed copy is no longer in {Path.GetDirectoryName(deleted)}";
                if (item.Files.FirstOrDefault(file => File.Exists(file.From)).From is { } again) return $"There is a {Path.GetFileName(again)} again";
                return null;

            case CopyAction:
                if (item.Files.Any(file => !File.Exists(file.To))) return "The copy has been moved, renamed or deleted since";
                if (item.Files.Any(file => !File.Exists(file.From) || !SameContent(file.From, file.To))) return "The copy is no longer the same as the original";
                return null;

            case AlternateAction:
                return player.HasAlternate(item.Files[0].From, item.Files[0].To) ? null : "It has been removed already";

            default:
                return "Not something this version can undo";
        }
    }

    /// <summary>Undoes the items it can, each whole or not at all.</summary>
    public static UndoResult Undo(OperationRun run, IEnumerable<OperationItem> items, PlayerSettings player) {
        var failures = new List<string>();
        int undone = 0;

        // Last first, as one change can have made room for the next.
        foreach (OperationItem item in items.OrderByDescending(item => item.Number)) {
            try {
                if (ProblemOf(item, player) is { } problem) {
                    failures.Add($"{item.Name}: {problem}");
                    continue;
                }

                switch (item.Action) {
                    case MergeAction: UndoMerge(item); break;
                    case RenameAction: UndoRename(item); break;
                    case DuplicateAction: UndoDuplicate(item, player); break;
                    case CopyAction: foreach ((_, string copy) in item.Files) File.Delete(copy); break;
                    case AlternateAction: player.RemoveAlternate(item.Files[0].From, item.Files[0].To); break;
                }

                undone++;
                MarkUndone(run.Folder, item.Number);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                failures.Add($"{item.Name}: {ex.Message}");
            }
        }

        return new UndoResult(undone, failures);
    }

    private static void UndoMerge(OperationItem item) {
        (string main, string backup) = item.Files[0];
        string temporary = main + ".undoing";
        var restored = new List<string>();

        try {
            // The merged script is kept too, so that nothing is lost by undoing.
            string merged = Path.Combine(Path.GetDirectoryName(backup)!, "Merged");
            Directory.CreateDirectory(merged);
            File.Copy(main, Path.Combine(merged, Path.GetFileName(main)), overwrite: true);

            foreach ((string from, string to) in item.Files.Skip(1)) {
                File.Copy(to, from);
                restored.Add(from);
            }

            // Last, and in one step: until then the merged script still has every axis.
            File.Copy(backup, temporary, overwrite: true);
            File.Move(temporary, main, overwrite: true);
        } catch {
            foreach (string path in restored.Append(temporary)) TryDelete(path);
            throw;
        }
    }

    private static void UndoRename(OperationItem item) {
        var done = new List<(string From, string To)>();

        try {
            foreach ((string from, string to) in item.Files) {
                File.Move(to, from);
                done.Add((from, to));
            }
        } catch {
            foreach ((string from, string to) in done) File.Move(from, to);
            throw;
        }
    }

    /// <summary>Puts the copy back, with its scripts, and in the lists it was in.</summary>
    private static void UndoDuplicate(OperationItem item, PlayerSettings player) {
        foreach ((string from, _) in item.Files) Directory.CreateDirectory(Path.GetDirectoryName(from)!);
        UndoRename(item);
        RemoveEmpty(Path.GetDirectoryName(item.Files[0].To)!);

        string gone = item.Files[0].From;
        string? kept = item.Changes.FirstOrDefault(change => change.What == KeptVideo).To;

        void PutBack(List<string>? videos, string how) {
            if (videos is null || videos.Contains(gone, StringComparer.OrdinalIgnoreCase)) return;

            int index = how == Replaced ? videos.FindIndex(path => string.Equals(path, kept, StringComparison.OrdinalIgnoreCase)) : -1;
            if (index >= 0) videos[index] = gone;
            else videos.Add(gone);
        }

        foreach ((string what, string from, string to) in item.Changes) {
            switch (what) {
                case AlternateAction: player.RemoveAlternate(from, to); break;
                case InPlaylist: PutBack(player.FindPlaylist(from)?.Videos, to); break;
                case InTag: PutBack(player.FindTag(from)?.Videos, to); break;
                case InFavorites: PutBack(player.Favorites, to); break;
                case FlaggedForDelete: PutBack(player.DeleteFlags, to); break;
            }
        }
    }

    /// <summary>Deletes a removed copy's folder, and those of its run and of them all, as far as nothing is in them.</summary>
    internal static void RemoveEmpty(string folder) {
        try {
            for (int i = 0; i < 3 && !Directory.EnumerateFileSystemEntries(folder).Any(); i++) {
                Directory.Delete(folder);
                folder = Path.GetDirectoryName(folder)!;
            }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // An empty folder left behind does no harm.
        }
    }

    private static void TryDelete(string path) {
        try {
            File.Delete(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // The error that led here is the one to report.
        }
    }

    private static bool SameContent(string a, string b) =>
        new FileInfo(a).Length == new FileInfo(b).Length && File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    // --- Moving from beside the app ---

    /// <summary>
    /// Moves the runs in <paramref name="oldRoot"/>, where they were kept at first, to
    /// <paramref name="root"/>. Each is copied and compared before the original is deleted, and one
    /// that cannot be moved stays where it is. Returns how many moved.
    /// </summary>
    public static int MoveOld(string oldRoot, string root) {
        if (!Directory.Exists(oldRoot)) return 0;

        int moved = 0;

        foreach (string run in Directory.GetDirectories(oldRoot)) {
            string target = Path.Combine(root, Path.GetFileName(run));
            if (!File.Exists(Path.Combine(run, MergeLog)) || Directory.Exists(target)) continue;

            string partial = target + ".partial";
            if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true);

            string[] files = Directory.GetFiles(run, "*", System.IO.SearchOption.AllDirectories);

            foreach (string file in files) {
                string copy = Path.Combine(partial, Path.GetRelativePath(run, file));
                Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
                File.Copy(file, copy);
                if (!SameContent(file, copy)) throw new IOException($"{file} did not copy correctly");
            }

            Directory.Move(partial, target);
            Directory.Delete(run, recursive: true);
            moved++;
        }

        // Only when nothing is left in it.
        if (!Directory.EnumerateFileSystemEntries(oldRoot).Any()) Directory.Delete(oldRoot);

        return moved;
    }
}

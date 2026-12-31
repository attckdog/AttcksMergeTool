using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>A per-axis script file, and the code of the axis it moves.</summary>
public sealed record AxisFile(string Path, string Axis);

/// <summary>A main script and the separate axis files that can be put inside it.</summary>
/// <param name="VideoPaths">The videos that use the script; empty when none does.</param>
/// <param name="Warnings">What to look at before merging, and what the merge would leave out.</param>
/// <param name="NeedsReview">Whether the files may not belong together, so it should not be chosen without a look.</param>
/// <param name="Problem">Why it cannot be merged, or null.</param>
public sealed record AxisMergeCandidate(
    string MainPath,
    IReadOnlyList<string> VideoPaths,
    IReadOnlyList<AxisFile> Axes,
    IReadOnlyList<string> Warnings,
    bool NeedsReview,
    string? Problem)
{
    public string ScriptName => Path.GetFileNameWithoutExtension(MainPath);

    public SceneScripts Scene => new(ScriptName, MainPath, [.. Axes.Select(axis => axis.Path)]);
}

/// <param name="Warnings">Axis files that could not be placed with any main script.</param>
public sealed record AxisMergePlan(IReadOnlyList<AxisMergeCandidate> Candidates, IReadOnlyList<string> Warnings, IReadOnlyList<string> MissingFolders);

public sealed record AxisMergeResult(int ScriptsMerged, int AxesMerged, IReadOnlyList<string> Failures, string? BackupFolder);

/// <summary>
/// Puts per-axis files such as <c>Scene.roll.funscript</c> inside their main script, in its
/// <c>axes</c> list. The originals are moved to a backup folder: left where they were, each
/// axis would be there twice.
/// </summary>
/// <remarks>
/// Only movement axes and numbered channels are merged. Files such as <c>Scene.valve</c> have
/// no agreed code to be stored under, so a player might no longer find them.
/// The main script is edited as JSON rather than through <see cref="Funscript"/>, which would
/// drop any field this app does not know.
/// </remarks>
public static class ScriptAxisMerger
{
    /// <summary>Where backups were kept at first, beside the app. See <see cref="OperationHistory.MoveOld"/>.</summary>
    public const string OldBackupFolderName = "Script Backups";
    public const string LogFileName = "merges.csv";

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };
    private static readonly JsonSerializerOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // --- Finding ---

    public static AxisMergePlan Find(ScriptNameFixSettings settings, IReadOnlyCollection<string>? videoExtensions = null, CancellationToken cancellationToken = default) {
        (PlayerLibraryScan scan, Func<string, bool> skipped) = ScriptNameFixer.Scan(settings, videoExtensions, cancellationToken);

        var videoNames = scan.Items.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var videosByScript = scan.Items
            .Where(item => item.Scene?.MainScriptPath is not null)
            .ToLookup(item => item.Scene!.MainScriptPath!, item => item.VideoPath, StringComparer.OrdinalIgnoreCase);

        List<string> mains = [], loose = [];

        foreach (string path in (scan.Files?.Keys ?? []).Where(path => ScriptNameFixer.IsScript(path) && !skipped(path)).Order(StringComparer.OrdinalIgnoreCase)) {
            string name = NameOf(path);

            // A name a video has is a main script, whatever it ends in.
            (videoNames.Contains(name) || !ScriptNameFixer.IsCompanion(name) ? mains : loose).Add(path);
        }

        ILookup<string, string> mainsByName = mains.ToLookup(NameOf, StringComparer.OrdinalIgnoreCase);
        ILookup<string, string> mainsByTitle = mains.ToLookup(path => TitleOf(NameOf(path)));

        // By main script, and whether the axis files have exactly its name.
        var groups = new SortedDictionary<(string Main, bool SameName), List<string>>(
            Comparer<(string Main, bool SameName)>.Create((a, b) =>
                StringComparer.OrdinalIgnoreCase.Compare(a.Main, b.Main) is var order and not 0 ? order : b.SameName.CompareTo(a.SameName)));
        var warnings = new List<string>();

        foreach (string path in loose) {
            string name = Path.GetFileNameWithoutExtension(path);
            string sceneName = name[..name.LastIndexOf('.')];

            bool sameName = mainsByName.Contains(sceneName);
            List<string> owners = [.. sameName ? mainsByName[sceneName] : mainsByTitle[TitleOf(sceneName)]];
            List<string> beside = [.. owners.Where(main => SameFolder(main, path))];

            if (beside.Count == 1) owners = beside;

            if (owners.Count == 1) {
                if (!groups.TryGetValue((owners[0], sameName), out List<string>? group)) groups[(owners[0], sameName)] = group = [];
                group.Add(path);
            } else {
                warnings.Add(owners.Count == 0
                    ? $"No main script found for this axis file: {path}"
                    : $"{owners.Count} main scripts could own this axis file, so it is left alone: {path}");
            }
        }

        AxisMergeCandidate?[] candidates = new AxisMergeCandidate?[groups.Count];
        var work = groups.ToList();

        Parallel.For(0, work.Count, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancellationToken }, i =>
            candidates[i] = CandidateFor(work[i].Key.Main, work[i].Key.SameName, work[i].Value, [.. videosByScript[work[i].Key.Main]]));

        return new AxisMergePlan([.. candidates.OfType<AxisMergeCandidate>()], warnings, scan.MissingFolders);
    }

    /// <summary>Reads the files to see what can be merged. Null when only valve files and the like were found.</summary>
    private static AxisMergeCandidate? CandidateFor(string main, bool sameName, List<string> files, List<string> videos) {
        var axes = new List<AxisFile>();
        var warnings = new List<string>();
        bool review = !sameName;

        List<AxisFile> mergeable = [.. files.Select(path => new AxisFile(path, AxisOf(path))).Where(axis => IsMergeable(axis.Axis))];
        if (mergeable.Count == 0) return null;

        if (!sameName) warnings.Add("The axis files are named a little differently from the main script.");

        foreach (string path in files.Where(path => !IsMergeable(AxisOf(path)))) {
            warnings.Add($"{Path.GetFileName(path)} stays a separate file: it is not a movement axis.");
        }

        foreach (IGrouping<string, AxisFile> sameAxis in mergeable.GroupBy(axis => axis.Axis)) {
            List<AxisFile> best = [.. sameAxis.Where(axis => SameFolder(axis.Path, main))];
            if (best.Count == 0) best = [.. sameAxis];

            if (best.Count > 1) {
                warnings.Add($"{sameAxis.Key} is left out: {string.Join(" and ", best.Select(axis => axis.Path))} are both for it.");
                continue;
            }

            axes.Add(best[0]);
            foreach (AxisFile other in sameAxis.Where(axis => axis != best[0])) warnings.Add($"Another {other.Axis} file is left alone: {other.Path}");
            if (!SameFolder(best[0].Path, main)) warnings.Add($"{Path.GetFileName(best[0].Path)} is in another folder: {Path.GetDirectoryName(best[0].Path)}");
        }

        JsonObject document;

        try {
            document = Read(main);
            _ = AxesOf(document);
        } catch (Exception ex) when (IsBadFile(ex)) {
            return new AxisMergeCandidate(main, videos, axes, warnings, review, $"The main script could not be read: {ex.Message}");
        }

        int mainMs = LastMs(document);

        foreach (AxisFile axis in axes.ToList()) {
            try {
                JsonObject axisDocument = Read(axis.Path);
                Add(document, axis, axisDocument);

                if (mainMs > 0 && DurationMatch.Of(mainMs, LastMs(axisDocument)) is { Fit: DurationFit.Longer or DurationFit.MuchShorter } length) {
                    review = true;
                    warnings.Add($"{Path.GetFileName(axis.Path)} ends {DurationMatch.Format(Math.Abs(length.DifferenceMs))} "
                                 + $"{(length.DifferenceMs > 0 ? "after" : "before")} the main script: it may be for another cut.");
                }
            } catch (Exception ex) when (IsBadFile(ex)) {
                axes.Remove(axis);
                warnings.Add($"{Path.GetFileName(axis.Path)} is left out: {ex.Message}");
            }
        }

        return new AxisMergeCandidate(main, videos, axes, warnings, review, axes.Count == 0 ? "None of the axis files can be merged" : null);
    }

    // --- Merging ---

    /// <summary>
    /// Merges each candidate, after copying every file it touches into a new folder under
    /// <paramref name="backupRoot"/>. One that fails is put back as it was.
    /// </summary>
    public static AxisMergeResult Apply(IEnumerable<AxisMergeCandidate> candidates, string backupRoot) {
        string backup = OperationHistory.NewRun(backupRoot);
        var failures = new List<string>();
        int scripts = 0, axes = 0, number = 0;

        foreach (AxisMergeCandidate candidate in candidates.Where(candidate => candidate.Problem is null)) {
            // A folder each, as scripts from different folders can share a name.
            string folder = Path.Combine(backup, (++number).ToString("000", CultureInfo.InvariantCulture));

            try {
                MergeOne(candidate, number, folder, Path.Combine(backup, LogFileName), failures);
                scripts++;
                axes += candidate.Axes.Count;
            } catch (Exception ex) when (IsBadFile(ex)) {
                failures.Add($"{candidate.ScriptName}: {ex.Message}");
            }
        }

        return new AxisMergeResult(scripts, axes, failures, Directory.Exists(backup) ? backup : null);
    }

    private static void MergeOne(AxisMergeCandidate candidate, int number, string backupFolder, string logPath, List<string> failures) {
        JsonObject document = Read(candidate.MainPath);
        foreach (AxisFile axis in candidate.Axes) Add(document, axis, Read(axis.Path));

        string json = document.ToJsonString(WriteOptions);

        // Read back the way the player and the merge read it, before anything is replaced.
        Funscript check = JsonSerializer.Deserialize<Funscript>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        foreach (AxisFile axis in candidate.Axes) {
            if (check.Axes?.Any(merged => IsAxis(merged.Id, axis.Axis) && merged.Actions is { Count: > 0 }) != true) {
                throw new InvalidDataException($"{axis.Axis} did not merge correctly");
            }
        }

        List<(string From, string To)> copies = [.. candidate.Axes
            .Select(axis => axis.Path).Prepend(candidate.MainPath)
            .Select(path => (path, Path.Combine(backupFolder, Path.GetFileName(path))))];

        // Both before the originals change: without a backup and a record of it, nothing is merged.
        Directory.CreateDirectory(backupFolder);
        foreach ((string from, string to) in copies) File.Copy(from, to);

        string time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        string header = File.Exists(logPath) ? string.Empty : "Time,Original,Backup" + Environment.NewLine;
        File.AppendAllText(logPath, header + string.Concat(copies.Select(copy =>
            $"{time},{ScriptNameFixer.Csv(copy.From)},{ScriptNameFixer.Csv(copy.To)}{Environment.NewLine}")), Encoding.UTF8);

        // Written beside the script and swapped in, so a failed write cannot leave half a script.
        string temporary = candidate.MainPath + ".merging";
        bool replaced = false;

        try {
            // No BOM: some funscript players reject it.
            File.WriteAllText(temporary, json, new UTF8Encoding(false));
            File.Move(temporary, candidate.MainPath, overwrite: true);
            replaced = true;

            foreach (AxisFile axis in candidate.Axes) File.Delete(axis.Path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            try {
                File.Delete(temporary);

                if (replaced) {
                    foreach ((string from, string to) in copies) {
                        if (from == candidate.MainPath || !File.Exists(from)) File.Copy(to, from, overwrite: true);
                    }
                }

                // Logged before it was tried, but it did not happen.
                OperationHistory.MarkUndone(Path.GetDirectoryName(logPath)!, number);
            } catch (Exception undo) when (undo is IOException or UnauthorizedAccessException) {
                failures.Add($"{candidate.ScriptName}: could not be put back ({undo.Message}). The originals are in {backupFolder}");
            }

            throw;
        }
    }

    /// <summary>Puts the axis in the main script's list, with the credits and tags of its file.</summary>
    /// <exception cref="InvalidDataException">The axis cannot be merged; the message says why.</exception>
    private static void Add(JsonObject main, AxisFile axis, JsonObject source) {
        if (source["actions"] is not JsonArray { Count: > 0 } actions) throw new InvalidDataException("it has no keyframes");
        if (source["axes"] is JsonArray { Count: > 0 }) throw new InvalidDataException("it has axes of its own inside it");
        if (IsInverted(source) != IsInverted(main)) throw new InvalidDataException("it is inverted and the main script is not, or the other way round");

        JsonArray axes = AxesOf(main);
        JsonObject? existing = axes.OfType<JsonObject>().FirstOrDefault(entry => IsAxis(TextOf(entry["id"]), axis.Axis));

        if (existing?["actions"] is JsonArray { Count: > 0 }) throw new InvalidDataException($"the main script already has {axis.Axis} inside it");

        if (existing is not null) {
            existing["actions"] = actions.DeepClone();
        } else {
            axes.Add(new JsonObject(NodeOptions) { ["id"] = axis.Axis, ["actions"] = actions.DeepClone() });
        }

        AddMetadata(main, source["metadata"] as JsonObject);
    }

    private static JsonArray AxesOf(JsonObject document) {
        if (document["axes"] is JsonArray axes) return axes;
        if (document["axes"] is not null) throw new InvalidDataException("its axes are not a list");

        var added = new JsonArray();
        document["axes"] = added;
        return added;
    }

    /// <summary>
    /// Whoever made an axis is credited in the merged script too, and the tag that marks made-up
    /// motion is kept, so it is not learned from as if someone had scripted it.
    /// </summary>
    private static void AddMetadata(JsonObject main, JsonObject? source) {
        if (main["metadata"] is JsonObject current && current.ContainsKey("type")) current["type"] = "multiaxis";
        if (source is null) return;

        if (main["metadata"] is not JsonObject metadata) main["metadata"] = metadata = new JsonObject(NodeOptions);

        foreach (string field in new[] { "creator", "license" }) {
            if (TextOf(source[field])?.Trim() is not { Length: > 0 } value) continue;

            string have = TextOf(metadata[field])?.Trim() ?? string.Empty;
            if (have.Split(',', StringSplitOptions.TrimEntries).Contains(value, StringComparer.OrdinalIgnoreCase) || have.Equals(value, StringComparison.OrdinalIgnoreCase)) continue;

            metadata[field] = have.Length == 0 ? value : $"{have}, {value}";
        }

        foreach (string field in new[] { "performers", "tags" }) {
            if (source[field] is not JsonArray values) continue;
            if (metadata[field] is not JsonArray have) metadata[field] = have = [];

            foreach (string value in values.Select(TextOf).OfType<string>()) {
                if (!have.Select(TextOf).Contains(value, StringComparer.OrdinalIgnoreCase)) have.Add(value);
            }
        }
    }

    // --- Reading ---

    private static JsonObject Read(string path) =>
        JsonNode.Parse(File.ReadAllText(path), NodeOptions) as JsonObject ?? throw new InvalidDataException("it is not a funscript");

    private static int LastMs(JsonObject document) =>
        document["actions"].Deserialize<List<ActionPoint?>>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })?
            .Max(action => action?.At) ?? 0;

    private static bool IsInverted(JsonObject document) => document["inverted"]?.GetValueKind() == JsonValueKind.True;

    private static string? TextOf(JsonNode? node) => node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    /// <summary>ArgumentException is what a property given twice raises.</summary>
    private static bool IsBadFile(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException or ArgumentException;

    // --- Names ---

    private static string NameOf(string path) => Path.GetFileNameWithoutExtension(path);

    private static string AxisOf(string path) {
        string name = NameOf(path);
        string suffix = name[(name.LastIndexOf('.') + 1)..];
        return FunscriptAxisMap.Resolve(suffix, suffix).ToUpperInvariant();
    }

    private static bool IsMergeable(string axis) => ScriptNameFixer.IsChannelCode(axis) && axis != FunscriptAxisMap.RootAxisId;

    private static bool IsAxis(string? id, string axis) => string.Equals(FunscriptAxisMap.Resolve(id, id), axis, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name's words without its tags, which are the same for two encodes of one video.</summary>
    private static string TitleOf(string name) {
        ScriptNameFixer.Words words = ScriptNameFixer.Words.Of(name);
        string title = string.Join(' ', words.Core.Count > 0 ? words.Core : words.All);

        // A name with no words at all matches nothing but itself.
        return title.Length > 0 ? title : name;
    }

    private static bool SameFolder(string a, string b) =>
        string.Equals(Path.GetDirectoryName(a), Path.GetDirectoryName(b), StringComparison.OrdinalIgnoreCase);
}

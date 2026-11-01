using System.Text.Json;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Reads who a scene credits from its funscripts' metadata: the <c>creator</c> and
/// <c>performers</c> fields of its main script and every per-axis sibling.
/// </summary>
/// <remarks>
/// Nothing here throws on a bad file. The credits are a courtesy at the end of the video, and
/// one unreadable script must not take the merge down with it - the script merge reads the
/// same files and reports a real problem with them.
/// </remarks>
public static class SceneCreditsReader
{
    /// <param name="scripts">The scene's scripts, or <c>null</c> for a video nothing scripts.</param>
    public static async Task<SceneCredits> ReadAsync(
        string sceneName,
        SceneScripts? scripts,
        CancellationToken cancellationToken = default) {
        var creators = new List<string>();
        var performers = new List<string>();

        IEnumerable<string> paths = scripts is null
            ? []
            : scripts.SiblingScriptPaths.Prepend(scripts.MainScriptPath).OfType<string>();

        foreach (string path in paths) {
            cancellationToken.ThrowIfCancellationRequested();

            if (await TryReadMetadataAsync(path, cancellationToken) is not { } metadata) continue;

            AddDistinct(creators, metadata.Creator);
            foreach (string performer in metadata.Performers ?? []) AddDistinct(performers, performer);
        }

        return new SceneCredits(sceneName, creators, performers);
    }

    private static void AddDistinct(List<string> values, string? value) {
        if (string.IsNullOrWhiteSpace(value)) return;

        string trimmed = value.Trim();
        if (!values.Contains(trimmed, StringComparer.OrdinalIgnoreCase)) values.Add(trimmed);
    }

    private static async Task<FunscriptMetadata?> TryReadMetadataAsync(string path, CancellationToken cancellationToken) {
        try {
            return (await ScriptReader.ReadAsync(path, cancellationToken)).Metadata;
        } catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException) {
            return null;
        }
    }
}

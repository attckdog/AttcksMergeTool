using System.Text.RegularExpressions;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// Traces a voice clip back to the performer who recorded it, from nothing but its path in the
/// audio library.
/// </summary>
/// <remarks>
/// The pack as shipped keeps each performer in a folder of their own (<c>Female/728Kaya [Kaya]/...</c>),
/// and <see cref="AudioSorter"/> keeps them in the file name (<c>Moaning/1-Low/728Kaya [Kaya] - x.mp3</c>),
/// so both are read. Only names <see cref="VoicePackCredits"/> knows are trusted as performers:
/// a guess from the folder layout could just as easily credit a category as a person.
/// </remarks>
public static partial class VoiceCreditResolver
{
    /// <summary>Credited when a clip sits directly in the library root, outside any pack folder.</summary>
    public const string UnknownSource = "Audio library";

    /// <param name="relativePath">The clip's path relative to the audio library root.</param>
    public static VoiceClipCredit Resolve(string relativePath) {
        string[] parts = relativePath.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0) return new VoiceClipCredit(null, UnknownSource);

        string fileName = Path.GetFileNameWithoutExtension(parts[^1]);
        int separator = fileName.IndexOf(" - ", StringComparison.Ordinal);

        // The file prefix first, then the folders from the innermost out: the nearest name is
        // the one most likely to be the performer's own.
        IEnumerable<string> candidates = parts[..^1].Reverse();
        if (separator > 0) candidates = candidates.Prepend(fileName[..separator]);

        foreach (string candidate in candidates) {
            if (VoicePackCredits.FindPerformer(WithoutAlias(candidate)) is { } credit) {
                return new VoiceClipCredit($"@{credit.Handle}", VoicePackCredits.PackName);
            }
        }

        return new VoiceClipCredit(null, parts.Length > 1 ? parts[0] : UnknownSource);
    }

    /// <summary>"728Kaya [Kaya]" -> "728Kaya": the pack puts a performer's other name in brackets.</summary>
    private static string WithoutAlias(string name) => BracketSuffix().Replace(name, string.Empty).Trim();

    [GeneratedRegex(@"\s*\[[^\]]*\]\s*$")]
    private static partial Regex BracketSuffix();
}

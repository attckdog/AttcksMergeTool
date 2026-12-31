using System.Text.RegularExpressions;

namespace AttcksMergeTool.Services;

/// <summary>
/// Who a video is by, as far as its file name and script say: the name in brackets that many
/// files start with, such as <c>[Studio] Scene.mp4</c>, and the creator its script records.
/// </summary>
public static partial class VideoAuthors
{
    /// <summary>What a name in brackets is instead of an author: a genre, a format or a size.</summary>
    private static readonly HashSet<string> NotAuthors = new(StringComparer.OrdinalIgnoreCase) {
        "2D", "3D", "VR", "SBS", "TB", "HD", "FHD", "UHD", "AI", "AV1", "MP4", "H264", "H265", "HEVC", "HMV", "PMV", "AMV", "MMD", "SFM", "VAM",
        "Cut", "Full", "Demo", "Preview", "Sub", "Uncensored", "Multi-axis", "Multiaxis", "Unknown", "None", "N/A"
    };

    /// <summary>Longer than any name; what is in brackets is then a sentence.</summary>
    private const int LongestName = 40;

    /// <summary>Every author, without repeats: the file name's first, then the script's.</summary>
    /// <param name="creator">The script's creator, or null.</param>
    public static IReadOnlyList<string> Of(string name, string? creator) {
        string leading = Leading().Match(name) is { Success: true } match ? match.Groups[1].Value : string.Empty;

        return [.. leading.Split(',').Concat((creator ?? string.Empty).Split(','))
            .Select(author => author.Trim())
            .Where(IsAuthor)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    private static bool IsAuthor(string text) =>
        text.Length is > 1 and <= LongestName
        && !NotAuthors.Contains(text)
        && !text.Contains("://", StringComparison.Ordinal)
        && text.Any(char.IsLetter)
        && !Format().IsMatch(text);

    [GeneratedRegex(@"^\s*[\[(]([^\])]+)[\])]")]
    private static partial Regex Leading();

    /// <summary>1080p, 4K, 4K60, 60fps and the like.</summary>
    [GeneratedRegex(@"^\d+\s*(p|k|kp|fps|hz|min|mins)\s*\d*\s*(p|fps)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Format();
}

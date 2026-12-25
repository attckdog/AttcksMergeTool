namespace AttcksMergeTool.Models;

/// <summary>
/// The last values used by the Sort Videos by Script tool, remembered so a library that is
/// sorted again and again does not have to be set up each time.
/// </summary>
public sealed class VideoSortSettings
{
    public const string DefaultMultiAxisFolder = "Multi-Axis";
    public const string DefaultSingleAxisFolder = "Single-Axis";
    public const string DefaultNoScriptFolder = "No Script";

    /// <summary>The folder of videos to sort. Empty until the tool is first used.</summary>
    public string VideoFolder { get; set; } = string.Empty;

    /// <summary>Walk every folder under <see cref="VideoFolder"/>, the sorted folders included.</summary>
    public bool IncludeVideoSubfolders { get; set; }

    /// <summary>Extra places funscripts are looked for, besides the videos' own folders.</summary>
    public List<string> ScriptFolders { get; set; } = [];

    public bool SearchScriptSubfolders { get; set; } = true;

    // Folder names, relative to the video folder unless absolute. Blank leaves those videos
    // where they are; two the same put both groups into one folder.
    public string MultiAxisFolder { get; set; } = DefaultMultiAxisFolder;
    public string SingleAxisFolder { get; set; } = DefaultSingleAxisFolder;
    public string NoScriptFolder { get; set; } = DefaultNoScriptFolder;

    /// <summary>Move the funscripts that sit beside a video along with it, so they stay paired.</summary>
    public bool MoveScriptsWithVideos { get; set; } = true;

    public VideoSortSettings Clone() {
        VideoSortSettings copy = (VideoSortSettings)MemberwiseClone();
        copy.ScriptFolders = [.. ScriptFolders];

        return copy;
    }

    /// <summary>Trims what a hand-edit or a stray dialog value could leave behind.</summary>
    public void Normalize() {
        VideoFolder = (VideoFolder ?? string.Empty).Trim();
        MultiAxisFolder = (MultiAxisFolder ?? string.Empty).Trim();
        SingleAxisFolder = (SingleAxisFolder ?? string.Empty).Trim();
        NoScriptFolder = (NoScriptFolder ?? string.Empty).Trim();

        ScriptFolders = [.. (ScriptFolders ?? [])
            .Where(folder => !string.IsNullOrWhiteSpace(folder))
            .Select(folder => folder.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}

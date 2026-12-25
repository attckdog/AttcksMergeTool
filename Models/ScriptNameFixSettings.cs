namespace AttcksMergeTool.Models;

/// <summary>What the Fix Script Names tool looks through, remembered between uses.</summary>
public sealed class ScriptNameFixSettings
{
    /// <summary>Searched for videos with no script. Empty until first used, when the player's folders fill it.</summary>
    public List<string> VideoFolders { get; set; } = [];

    /// <summary>Searched for scripts, as well as the video folders.</summary>
    public List<string> ScriptFolders { get; set; } = [];

    /// <summary>
    /// Folders left out entirely, videos and scripts alike, such as one of videos still
    /// waiting to be scripted.
    /// </summary>
    public List<string> SkipFolders { get; set; } = [];

    public bool IncludeSubfolders { get; set; } = true;

    public ScriptNameFixSettings Clone() {
        var copy = (ScriptNameFixSettings)MemberwiseClone();
        copy.VideoFolders = [.. VideoFolders];
        copy.ScriptFolders = [.. ScriptFolders];
        copy.SkipFolders = [.. SkipFolders];
        return copy;
    }

    public void Normalize() {
        VideoFolders = PlayerSettings.CleanFolders(VideoFolders);
        ScriptFolders = PlayerSettings.CleanFolders(ScriptFolders);
        SkipFolders = PlayerSettings.CleanFolders(SkipFolders);
    }
}

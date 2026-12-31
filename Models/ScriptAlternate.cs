namespace AttcksMergeTool.Models;

/// <summary>A script linked to a video it is not named for, so the player can offer it. The file stays where it is.</summary>
/// <remarks>
/// The video is known by name, as scripts are everywhere else in the app, so the link holds
/// when the video is moved to another folder.
/// </remarks>
public sealed class ScriptAlternate
{
    /// <summary>The video's file name, without its extension.</summary>
    public string Video { get; set; } = string.Empty;

    /// <summary>The full path of the main script. Axis files named for it, beside it, go with it.</summary>
    public string Script { get; set; } = string.Empty;
}

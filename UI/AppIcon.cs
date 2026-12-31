namespace AttcksMergeTool.UI;

/// <summary>The app's logo, as the icon of its windows and as a picture. Shared, so never dispose either.</summary>
internal static class AppIcon
{
    /// <summary>For title bars and the taskbar. Holds every size, and Windows Forms picks from them.</summary>
    public static Icon Window { get; } = new(Open("AttcksMergeTool.app.ico"));

    /// <summary>The logo at 512 pixels, to be scaled down to where it is shown.</summary>
    public static Image Logo { get; } = Image.FromStream(Open("AttcksMergeTool.logo.png"));

    // Left open: an Image reads from its stream for as long as it lives.
    private static Stream Open(string name) => typeof(AppIcon).Assembly.GetManifestResourceStream(name)
        ?? throw new InvalidOperationException($"{name} is missing from this build.");
}

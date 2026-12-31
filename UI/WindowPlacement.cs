namespace AttcksMergeTool.UI;

internal static class WindowPlacement
{
    /// <summary>Puts <paramref name="form"/> exactly over <paramref name="parent"/>, maximized if that is. For use as it loads.</summary>
    public static void Cover(this Form form, Form parent) {
        // The size to go back to when it is no longer maximized.
        form.Bounds = parent.WindowState == FormWindowState.Normal ? parent.Bounds : parent.RestoreBounds;
        if (parent.WindowState == FormWindowState.Maximized) form.WindowState = FormWindowState.Maximized;
    }
}

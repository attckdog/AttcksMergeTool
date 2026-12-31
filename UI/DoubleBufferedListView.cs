namespace AttcksMergeTool.UI;

/// <summary>
/// A <see cref="ListView"/> that paints itself off-screen before it paints itself on screen.
/// </summary>
/// <remarks>
/// The video list draws its own rows, and moving the mouse across it repaints a whole row at a
/// time - background first, then the text back over it. Undoubled, that shows as a flicker
/// following the pointer down the list. <see cref="Control.DoubleBuffered"/> is protected, so
/// switching it on means deriving; there is nothing to set from outside.
/// </remarks>
internal sealed class DoubleBufferedListView : ListView
{
    private bool _ignoreThemeChange;

    public DoubleBufferedListView() => DoubleBuffered = true;

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);

        // Posted, because dark mode sets its own look on the list after this.
        BeginInvoke(ApplyLook);
    }

    /// <summary>
    /// Dark scrollbars without the rest of the dark Explorer look, which rules lines off every
    /// column down the empty space below the last row and tints a selected row over its text.
    /// </summary>
    /// <remarks>
    /// The list picks up its look when told the theme changed, but the scrollbars read theirs each
    /// time they are drawn. So the list is given a plain look, and the change to the one with
    /// the dark scrollbars is kept from it.
    /// </remarks>
    private void ApplyLook() {
        _ = SetWindowTheme(Handle, "DarkMode_CFD", null);

        _ignoreThemeChange = true;
        _ = SetWindowTheme(Handle, "DarkMode_Explorer", null);
        _ignoreThemeChange = false;
    }

    protected override void WndProc(ref Message m) {
        const int WM_THEMECHANGED = 0x031A;
        if (m.Msg == WM_THEMECHANGED && _ignoreThemeChange) return;

        base.WndProc(ref m);
    }

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string appName, string? idList);
}

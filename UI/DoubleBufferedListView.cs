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

    /// <summary>An empty image list of the tiles' size, which is what makes the icons that large. Zero for none.</summary>
    private IntPtr _tileImages;
    private Size _tile;

    public DoubleBufferedListView() => DoubleBuffered = true;

    protected override void OnHandleCreated(EventArgs e) {
        base.OnHandleCreated(e);

        // Posted, because dark mode sets its own look on the list after this.
        BeginInvoke(ApplyLook);
        ApplyTiles();
    }

    /// <summary>
    /// Shows the items as tiles of this size, side by side and spread over the width. They are the
    /// icons of the large icon view, with nothing on them, for the owner to draw.
    /// </summary>
    /// <remarks>Not the list's own tile view, which a virtual list cannot have.</remarks>
    public void ShowTiles(Size tile) {
        _tile = tile;
        View = View.LargeIcon;
        ApplyTiles();
        if (IsHandleCreated) ApplyLook();
    }

    /// <summary>Shows the items as rows again.</summary>
    public void ShowRows() {
        View = View.Details;
        if (IsHandleCreated) ApplyLook();
    }

    /// <summary>Where the tile of an item is. The item's own bounds take in the label under it as well.</summary>
    public Rectangle TileBounds(int index) {
        Rectangle icon = GetItemRect(index, ItemBoundsPortion.Icon);
        return new Rectangle(icon.X + ((icon.Width - _tile.Width) / 2), icon.Y + ((icon.Height - _tile.Height) / 2), _tile.Width, _tile.Height);
    }

    private void ApplyTiles() {
        if (!IsHandleCreated || _tile.IsEmpty) return;

        // Not an ImageList, whose images can be no larger than 256 pixels, which is too small on a high-DPI screen.
        IntPtr old = _tileImages;
        _tileImages = ImageList_Create(_tile.Width, _tile.Height, 0, 0, 1);
        _ = SendMessage(Handle, LVM_SETIMAGELIST, 0, _tileImages);
        if (old != IntPtr.Zero) _ = ImageList_Destroy(old);

        SpreadTiles();
    }

    /// <summary>Shares the width out between as many tiles as fit.</summary>
    private void SpreadTiles() {
        if (!IsHandleCreated || _tile.IsEmpty || View != View.LargeIcon) return;

        int gap = LogicalToDeviceUnits(6);
        // Room for the scrollbar is kept, so that one appearing does not move a tile to the next line.
        int width = Width - SystemInformation.VerticalScrollBarWidth - 2;
        int across = Math.Max(1, width / (_tile.Width + gap));
        int cell = Math.Max(_tile.Width + gap, width / across);
        _ = SendMessage(Handle, LVM_SETICONSPACING, 0, ((_tile.Height + gap) << 16) | (cell & 0xFFFF));
        _ = SendMessage(Handle, LVM_ARRANGE, 0, 0);
        Invalidate();
    }

    protected override void OnResize(EventArgs e) {
        base.OnResize(e);
        SpreadTiles();
    }

    protected override void Dispose(bool disposing) {
        base.Dispose(disposing);

        // Once the list that uses it is gone.
        if (_tileImages != IntPtr.Zero) _ = ImageList_Destroy(_tileImages);
        _tileImages = IntPtr.Zero;
    }

    /// <summary>
    /// Dark scrollbars without the rest of the dark Explorer look, which rules lines off every
    /// column down the empty space below the last row and tints a selected row over its text.
    /// </summary>
    /// <remarks>
    /// The list picks up its look when told the theme changed, but the scrollbars read theirs each
    /// time they are drawn. So the list is given a plain look, and the change to the one with
    /// the dark scrollbars is kept from it. It reads its look again when its view changes.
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

    private const int LVM_SETIMAGELIST = 0x1003;
    private const int LVM_ARRANGE = 0x1016;
    private const int LVM_SETICONSPACING = 0x1035;

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    private static extern IntPtr ImageList_Create(int width, int height, uint flags, int initial, int grow);

    [System.Runtime.InteropServices.DllImport("comctl32.dll")]
    private static extern bool ImageList_Destroy(IntPtr images);

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr window, string appName, string? idList);
}

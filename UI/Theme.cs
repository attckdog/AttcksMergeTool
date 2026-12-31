using System.Drawing.Drawing2D;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.UI;

/// <summary>
/// The dark palette and fonts for the app, named once so the raw
/// <see cref="Color.FromArgb(int, int, int)"/> triplets stop being scattered through
/// the layout code.
/// </summary>
/// <remarks>
/// Surfaces are neutral greys that get lighter the nearer they are to the user: a well is
/// recessed, a card is raised. There is one accent, the blue, for the action a window is for and
/// for what is selected. Green and red are kept for what is on or done, and what is wrong or
/// destructive.
/// </remarks>
internal static class Theme
{
    // --- Surfaces, darkest first ---

    /// <summary>Background for content areas that should read as recessed.</summary>
    public static readonly Color Well = Color.FromArgb(22, 22, 24);

    public static readonly Color Window = Color.FromArgb(30, 30, 33);
    public static readonly Color SidePanel = Color.FromArgb(34, 34, 38);

    /// <summary>A group of related settings, raised off the panel it sits on.</summary>
    public static readonly Color Card = Color.FromArgb(41, 41, 46);

    public static readonly Color Toolbar = Color.FromArgb(41, 41, 46);

    /// <summary>Background for an input the user can type into, against the window or a card.</summary>
    public static readonly Color Field = Color.FromArgb(52, 52, 58);

    /// <summary>The hairline round cards and buttons, and between the parts of a window.</summary>
    public static readonly Color Border = Color.FromArgb(68, 68, 76);

    // --- Button fills ---

    public static readonly Color PrimaryAction = Color.FromArgb(40, 112, 196);
    public static readonly Color SecondaryAction = Color.FromArgb(60, 60, 67);

    /// <summary>A button for something that is switched on, such as a connected device.</summary>
    public static readonly Color ConfirmAction = Color.FromArgb(38, 126, 80);

    /// <summary>Actions that stop or discard work, kept visually distinct from the rest.</summary>
    public static readonly Color DestructiveAction = Color.FromArgb(176, 48, 52);

    // --- Text ---

    public static readonly Color Text = Color.FromArgb(236, 236, 240);

    /// <summary>De-emphasised text, for the hints under a setting.</summary>
    public static readonly Color MutedText = Color.FromArgb(164, 164, 174);

    /// <summary>The caption of a button that cannot be pressed.</summary>
    public static readonly Color InactiveText = Color.FromArgb(118, 118, 128);

    /// <summary>Text for something that is present, on or finished.</summary>
    public static readonly Color Success = Color.FromArgb(104, 204, 140);

    /// <summary>Text for something worth a look, and marks that should stand out from the accent.</summary>
    public static readonly Color Warning = Color.FromArgb(236, 190, 96);

    /// <summary>
    /// Text for a value that is missing and that the user probably wants to do something
    /// about. Lighter than <see cref="DestructiveAction"/>, which is a button fill and reads
    /// as mud at text size against the dark background.
    /// </summary>
    public static readonly Color MissingValue = Color.FromArgb(240, 112, 112);

    /// <summary>
    /// Text for a video switched off in the list, across its whole row. The same red as
    /// <see cref="MissingValue"/>, for the same reason: it is why that video will not be merged.
    /// </summary>
    public static readonly Color DisabledText = MissingValue;

    /// <summary>
    /// Hyperlink text. The WinForms default blue is too dark to read against
    /// <see cref="Window"/>.
    /// </summary>
    public static readonly Color Link = Color.FromArgb(116, 176, 250);

    // --- Fonts ---

    /// <summary>The log font at its default size.</summary>
    public static Font LogFont { get; } = LogFontOfSize(DefaultLogFontSize);

    public const float DefaultLogFontSize = 10F;

    /// <summary>
    /// The log font at <paramref name="points"/>. Callers own what they get back and must
    /// dispose it, which is why <see cref="LogFont"/> stays separate as the shared default.
    /// </summary>
    public static Font LogFontOfSize(float points) => new("Consolas", points);

    /// <summary>Maps a service-layer log level onto its display colour.</summary>
    public static Color ForLogLevel(LogLevel level) => level switch {
        LogLevel.Success => Success,
        LogLevel.Warning => Warning,
        LogLevel.Error => MissingValue,
        LogLevel.Heading => Link,
        _ => Color.FromArgb(204, 204, 210)
    };

    // --- Drawing ---

    /// <summary><paramref name="colour"/> moved towards white by <paramref name="amount"/>, or towards black if negative.</summary>
    public static Color Shade(Color colour, float amount) {
        int target = amount < 0 ? 0 : 255;
        float share = Math.Abs(amount);

        int Move(int channel) => (int)(channel + ((target - channel) * share));

        return Color.FromArgb(Move(colour.R), Move(colour.G), Move(colour.B));
    }

    /// <summary>Fills a rounded rectangle, and outlines it when <paramref name="border"/> is given.</summary>
    public static void FillRounded(Graphics g, RectangleF bounds, float radius, Color fill, Color? border = null) {
        if (bounds.Width <= 0 || bounds.Height <= 0) return;

        SmoothingMode smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        using var path = new GraphicsPath();
        path.AddRoundedRectangle(bounds, new SizeF(radius * 2, radius * 2));

        using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);

        if (border is { } colour) {
            using var pen = new Pen(colour);
            g.DrawPath(pen, path);
        }

        g.SmoothingMode = smoothing;
    }

    /// <summary>Paints a list's column header: the bar, a hairline under it, and the muted caption.</summary>
    public static void DrawColumnHeader(DrawListViewColumnHeaderEventArgs e, string text, Font font, int inset) {
        using (var background = new SolidBrush(Toolbar)) e.Graphics.FillRectangle(background, e.Bounds);
        using (var line = new Pen(Border)) e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);

        TextFormatFlags alignment = e.Header?.TextAlign switch {
            HorizontalAlignment.Right => TextFormatFlags.Right,
            HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
            _ => TextFormatFlags.Left
        };

        // Ellipsis, because a right-aligned header that does not fit is otherwise clipped
        // at its front - the end the reader needs to tell one column from another.
        TextRenderer.DrawText(e.Graphics, text, font, Rectangle.Inflate(e.Bounds, -inset, 0), MutedText,
            alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    /// <summary>
    /// Draws a whole list row: its background, its tick box if the list has them, then every cell
    /// across it.
    /// </summary>
    /// <remarks>
    /// All of it here, from a DrawItem handler, rather than the background here and the text in a
    /// DrawSubItem handler, which is the split the documentation suggests. Moving the mouse over a
    /// row repaints it through DrawItem alone, without the per-subitem events following, so a
    /// handler that filled the background and left the text to them blanked every cell but the
    /// name as soon as the pointer crossed the row.
    /// </remarks>
    public static void DrawRow(DrawListViewItemEventArgs e, int inset, Color? selection = null) {
        if (e.Item.ListView is not { } list) return;

        bool selected = e.Item.Selected;
        using (var brush = new SolidBrush(selected ? selection ?? PrimaryAction : list.BackColor)) e.Graphics.FillRectangle(brush, e.Bounds);

        // Walked left to right from the row's own left edge, which already accounts for how
        // far the list is scrolled; a subitem's own Bounds cannot be used, because the first
        // one reports the whole row rather than the name column.
        int x = e.Bounds.X;

        for (int column = 0; column < list.Columns.Count && column < e.Item.SubItems.Count; column++) {
            int width = list.Columns[column].Width;
            var cell = new Rectangle(x + inset, e.Bounds.Y, width - (2 * inset), e.Bounds.Height);

            if (column == 0 && list.CheckBoxes) {
                // In the space the list keeps for it, which is where a click ticks it.
                int start = e.Item.GetBounds(ItemBoundsPortion.Label).X;
                float size = Math.Min(start - x, e.Bounds.Height) * 0.62F;
                DrawCheck(e.Graphics, new RectangleF(x + ((start - x - size) / 2), e.Bounds.Y + ((e.Bounds.Height - size) / 2), size, size), e.Item.Checked);
                cell = Rectangle.FromLTRB(start + 2, cell.Top, cell.Right, cell.Bottom);
            }

            TextFormatFlags alignment = list.Columns[column].TextAlign switch {
                HorizontalAlignment.Right => TextFormatFlags.Right,
                HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
                _ => TextFormatFlags.Left
            };

            // A selected row overrides the cell's own colour: muted grey on the selection
            // colour is the one combination that fails.
            TextRenderer.DrawText(e.Graphics, e.Item.SubItems[column].Text, list.Font, cell, selected ? Color.White : e.Item.SubItems[column].ForeColor,
                alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            x += width;
        }
    }

    private static void DrawCheck(Graphics g, RectangleF box, bool ticked) {
        FillRounded(g, box, box.Width / 6, ticked ? PrimaryAction : Field, ticked ? Link : MutedText);
        if (!ticked) return;

        SmoothingMode smoothing = g.SmoothingMode;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        PointF At(float x, float y) => new(box.X + (box.Width * x), box.Y + (box.Height * y));

        using var tick = new Pen(Text, box.Width * 0.14F);
        g.DrawLines(tick, [At(0.24F, 0.52F), At(0.44F, 0.72F), At(0.78F, 0.3F)]);
        g.SmoothingMode = smoothing;
    }

    /// <summary>
    /// An unticked and a ticked box for a tree with tick boxes, whose own are white even in dark
    /// mode. The caller disposes the list.
    /// </summary>
    public static ImageList NewCheckImages() {
        // The size a TreeView shows state images at whatever they are drawn at.
        var images = new ImageList { ImageSize = new Size(16, 16), ColorDepth = ColorDepth.Depth32Bit };

        // Made now, so that each image is copied in as it is added rather than when first shown.
        _ = images.Handle;

        foreach (bool ticked in new[] { false, true }) {
            using var image = new Bitmap(16, 16);

            using (Graphics g = Graphics.FromImage(image)) DrawCheck(g, new RectangleF(1.5F, 1.5F, 12, 12), ticked);

            images.Images.Add(image);
        }

        return images;
    }

    /// <summary>Gives a right-click or drop-down menu the dark palette.</summary>
    public static void StyleMenu(ToolStripDropDown menu) {
        menu.Renderer = new ToolStripProfessionalRenderer(new DarkMenuColors());
        menu.BackColor = Toolbar;
        menu.ForeColor = Text;
    }
}

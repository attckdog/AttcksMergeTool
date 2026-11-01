using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;

using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>
/// The credits that close the merged video: every scene that credits anyone, a few to a
/// slide, each slide drawn to a still image the video stage encodes like any other segment.
/// </summary>
public static class CreditSlides
{
    /// <summary>The most scenes one slide lists.</summary>
    public const int ScenesPerSlide = 4;

    /// <summary>How long each slide stays on screen.</summary>
    public const int SlideDurationMs = 1500;

    /// <summary>The chapter the slides are gathered under.</summary>
    public const string ChapterName = "Credits";

    private const string FontFamily = "Segoe UI";

    /// <summary>
    /// The scenes that credit anyone, in merge order, split into slides. A scene with nobody to
    /// credit is left off rather than shown as a bare title.
    /// </summary>
    public static IReadOnlyList<SceneCredits[]> Paginate(IEnumerable<SceneCredits> scenes) =>
        [.. scenes.Where(scene => scene.HasAny).Chunk(ScenesPerSlide)];

    /// <summary>
    /// The frame size a "width:height" resolution names, or 1920x1080 when it does not parse -
    /// <see cref="AppSettings.Normalize"/> keeps the setting valid, so that is only a safety net.
    /// </summary>
    public static Size FrameSize(string targetResolution) {
        string[] parts = targetResolution.Split(':');

        return parts.Length == 2
               && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int width)
               && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int height)
               && width > 0 && height > 0
            ? new Size(width, height)
            : new Size(1920, 1080);
    }

    /// <summary>Draws one slide to a PNG at <paramref name="path"/>.</summary>
    /// <param name="slideNumber">One-based, shown beside the heading when there is more than one slide.</param>
    /// <remarks>
    /// Drawn with GDI's <see cref="System.Windows.Forms.TextRenderer"/> rather than GDI+, because
    /// GDI falls back to another font for characters Segoe UI lacks - scene names and credits
    /// are often Japanese - where GDI+ draws empty boxes. GDI writes no alpha, so the bitmap is
    /// 24-bit: on a 32-bit one every glyph would come out transparent.
    /// </remarks>
    public static void Render(IReadOnlyList<SceneCredits> scenes, int slideNumber, int slideCount, Size frame, string path) {
        using var bitmap = new Bitmap(frame.Width, frame.Height, PixelFormat.Format24bppRgb);

        using (Graphics graphics = Graphics.FromImage(bitmap)) {
            graphics.Clear(Color.Black);

            // Laid out for 1080 lines and scaled, so every resolution gets the same slide.
            float scale = frame.Height / 1080f;
            int Scaled(float value) => (int)Math.Round(value * scale);

            using var headingFont = new Font(FontFamily, 40 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            using var nameFont = new Font(FontFamily, 44 * scale, FontStyle.Bold, GraphicsUnit.Pixel);
            using var lineFont = new Font(FontFamily, 30 * scale, FontStyle.Regular, GraphicsUnit.Pixel);

            int margin = Scaled(60);
            int width = frame.Width - (2 * margin);

            string heading = slideCount > 1 ? $"{ChapterName}  {slideNumber}/{slideCount}" : ChapterName;
            Draw(graphics, heading, headingFont, new Rectangle(margin, margin, width, Scaled(70)), Color.FromArgb(150, 150, 150));

            // Each scene gets a quarter of the space below the heading whatever the slide holds,
            // and a part-filled slide is centred, so the text never jumps between slides.
            int top = margin + Scaled(100);
            int rowHeight = (frame.Height - top - margin) / ScenesPerSlide;
            top += (ScenesPerSlide - scenes.Count) * rowHeight / 2;

            foreach (SceneCredits scene in scenes) {
                int nameHeight = nameFont.Height;

                Draw(graphics, scene.SceneName, nameFont, new Rectangle(margin, top, width, nameHeight), Color.White);
                Draw(graphics, string.Join("\n", scene.Lines), lineFont,
                    new Rectangle(margin, top + nameHeight, width, rowHeight - nameHeight - Scaled(10)),
                    Color.FromArgb(215, 215, 215), wrap: true);

                top += rowHeight;
            }
        }

        bitmap.Save(path, ImageFormat.Png);
    }

    private static void Draw(Graphics graphics, string text, Font font, Rectangle bounds, Color color, bool wrap = false) {
        var flags = System.Windows.Forms.TextFormatFlags.HorizontalCenter
                    | System.Windows.Forms.TextFormatFlags.NoPrefix
                    | System.Windows.Forms.TextFormatFlags.NoPadding
                    | System.Windows.Forms.TextFormatFlags.EndEllipsis;

        if (wrap) flags |= System.Windows.Forms.TextFormatFlags.WordBreak;

        System.Windows.Forms.TextRenderer.DrawText(graphics, text, font, bounds, color, Color.Black, flags);
    }
}

namespace AttcksMergeTool.Services;

/// <summary>Tells a picture that shows nothing, such as one taken during a fade, from one that does.</summary>
public static class BlankPicture
{
    private const int Dark = 32;
    private const int Bright = 235;

    /// <summary>How much of it has to be that dark or bright. Not all of it, for a watermark in the corner.</summary>
    private const double Share = 0.98;

    /// <summary>Whether the picture at <paramref name="path"/> is all black or all white. False when it cannot be read.</summary>
    public static bool IsBlank(string path) {
        try {
            using var picture = new Bitmap(path);
            return IsBlank(picture);
        } catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException) {
            return false;
        }
    }

    public static bool IsBlank(Bitmap picture) {
        const int Columns = 64, Rows = 36;
        int dark = 0, bright = 0;

        for (int row = 0; row < Rows; row++) {
            for (int column = 0; column < Columns; column++) {
                Color colour = picture.GetPixel(column * picture.Width / Columns, row * picture.Height / Rows);
                double light = (0.299 * colour.R) + (0.587 * colour.G) + (0.114 * colour.B);

                if (light <= Dark) dark++;
                else if (light >= Bright) bright++;
            }
        }

        return Math.Max(dark, bright) >= Columns * Rows * Share;
    }
}

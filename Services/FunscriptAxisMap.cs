namespace AttcksMergeTool.Services;

/// <summary>
/// Translates the friendly axis names used in filenames and embedded axis ids
/// ("surge", "twist", ...) into the canonical funscript axis codes.
/// </summary>
public static class FunscriptAxisMap
{
    /// <summary>Axis id for the primary stroke track, which lives at the document root.</summary>
    public const string RootAxisId = "L0";

    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase) {
        { "surge", "L1" },
        { "sway", "L2" },
        { "twist", "R0" },
        { "roll", "R1" },
        { "pitch", "R2" }
    };

    /// <summary>The friendly name of an axis code, as used in file names: "twist" for R0. A code without one is its own name.</summary>
    public static string AliasOf(string code) =>
        Map.FirstOrDefault(entry => entry.Value.Equals(code, StringComparison.OrdinalIgnoreCase)).Key ?? code;

    /// <summary>
    /// Whether <paramref name="name"/>, an axis alias or code, is a movement axis other than
    /// the main stroke: surge, sway, twist, roll, pitch, or another L or R channel.
    /// </summary>
    /// <remarks>
    /// This is what makes a script multi-axis. Files such as <c>Scene.easy.funscript</c> or
    /// <c>Scene.handy.funscript</c> are other versions of the main script, and vibration,
    /// valve and suction tracks move nothing on a stroker such as the SR6.
    /// </remarks>
    public static bool IsExtraMotionAxis(string? name) {
        string code = Resolve(name, name);

        return code.Length == 2
               && char.ToUpperInvariant(code[0]) is 'L' or 'R'
               && char.IsAsciiDigit(code[1])
               && !string.Equals(code, RootAxisId, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Maps <paramref name="name"/> to its axis code, or returns <paramref name="fallback"/>
    /// unchanged when the name is not a known alias (custom axes pass through as-is).
    /// </summary>
    public static string Resolve(string? name, string? fallback) =>
        name is not null && Map.TryGetValue(name, out string? mapped)
            ? mapped
            : fallback ?? name ?? string.Empty;
}

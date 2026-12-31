using System.Text.RegularExpressions;

using AttcksMergeTool.Services;

namespace AttcksMergeTool.Models;

/// <summary>
/// Everything the user can configure, as it is stored in <c>settings.json</c>. Mutable and
/// JSON round-trippable, which is what separates it from <see cref="MergeOptions"/> - that
/// one is the frozen, already-resolved snapshot a running job reads.
/// </summary>
/// <remarks>
/// Every default here is the value the code used before any of this was configurable, so a
/// missing or empty settings file reproduces the old behaviour exactly.
/// </remarks>
public sealed class AppSettings
{
    /// <summary>Accepted form for <see cref="TargetResolution"/>, as ffmpeg's scale filter wants it.</summary>
    private static readonly Regex ResolutionPattern = new(@"^\d{1,5}:\d{1,5}$", RegexOptions.Compiled);

    public const string DefaultTargetResolution = "1920:1080";

    /// <summary>Starting width of the side panel, and the width it returns to if the stored one is unusable.</summary>
    public const int DefaultSidePanelWidth = 340;

    /// <summary>
    /// Narrowest the side panel may be dragged. Below this the trim inputs and the reorder
    /// buttons start clipping, so the splitter stops here rather than letting the panel
    /// be collapsed into something that cannot be used.
    /// </summary>
    public const int MinSidePanelWidth = 260;

    public const string DefaultFfmpegPath = "ffmpeg";
    public const string DefaultFfprobePath = "ffprobe";

    // --- Paths ---

    public string InputFolder { get; set; } = MergeOptions.DefaultInputFolder;

    /// <summary>
    /// Scan every folder under <see cref="InputFolder"/> as well as its top level.
    /// </summary>
    /// <remarks>
    /// Off, like the rest of this file: the top level alone is what the scan did before the
    /// option existed. Scenes are still identified by filename wherever they sit, so a
    /// recursive scan that finds one name in two folders is reported rather than guessed at.
    /// </remarks>
    public bool IncludeInputSubfolders { get; set; }

    public string TempFolder { get; set; } = MergeOptions.DefaultTempFolder;

    /// <summary>Where the merged video and script land. Empty means "beside the executable".</summary>
    public string OutputFolder { get; set; } = string.Empty;

    public string ConcatListFile { get; set; } = MergeOptions.DefaultConcatListFile;

    /// <summary>
    /// The voice clip library: packs dropped in here can be injected into any video's audio.
    /// Relative to the executable, like every other folder.
    /// </summary>
    public string AudioFolder { get; set; } = AudioLibrary.DefaultFolder;
    public string ChapterMetadataFile { get; set; } = MergeOptions.DefaultChapterMetadataFile;

    // --- External tools ---

    /// <summary>
    /// The ffmpeg executable. A bare name is looked up on PATH; anything containing a directory
    /// separator is taken as a path. Same for <see cref="FfprobePath"/>.
    /// </summary>
    public string FfmpegPath { get; set; } = DefaultFfmpegPath;

    public string FfprobePath { get; set; } = DefaultFfprobePath;

    // --- Encoding ---

    public bool UseNvenc { get; set; } = true;
    public bool UseAv1 { get; set; } = true;

    /// <summary>ffmpeg scale/pad target, in "width:height" form.</summary>
    public string TargetResolution { get; set; } = DefaultTargetResolution;

    public int TargetFps { get; set; } = 60;
    public int MaxParallelEncodes { get; set; } = 3;

    /// <summary>Constant-quality value for the AV1 encoders. Lower is better quality.</summary>
    public int Av1Quality { get; set; } = 30;

    /// <summary>Constant-quality value for the H.264 encoders. Lower is better quality.</summary>
    public int H264Quality { get; set; } = 23;

    /// <summary>NVENC preset, shared by both hardware encoders: p1 (fastest) to p7 (best).</summary>
    public string NvencPreset { get; set; } = "p4";

    /// <summary>libsvtav1 preset, 0 (slowest) to 13 (fastest).</summary>
    public string Av1SoftwarePreset { get; set; } = "8";

    /// <summary>libx264 preset, "ultrafast" to "veryslow".</summary>
    public string X264Preset { get; set; } = "fast";

    public string AudioBitrate { get; set; } = "192k";
    public int AudioChannels { get; set; } = 2;
    public int AudioSampleRate { get; set; } = 48000;

    // --- Merge and script ---

    /// <summary>Base filename for the merged outputs, without extension.</summary>
    public string OutputName { get; set; } = MergeOptions.DefaultOutputName;

    /// <summary>
    /// Insert a stretch of black between scenes, long enough for every axis to reach the
    /// position the next scene opens at without exceeding <see cref="MaxAxisSpeed"/>.
    /// </summary>
    public bool InsertTransitionGaps { get; set; } = true;

    /// <summary>
    /// Ceiling on axis travel across a scene seam, in position units per second. It is what
    /// sizes the black gap: the slower the limit, the longer the gap has to be.
    /// </summary>
    public int MaxAxisSpeed { get; set; } = 100;

    /// <summary>
    /// Close the merged video with credits slides naming who made each scene and whose voice
    /// clips were mixed into it.
    /// </summary>
    /// <remarks>
    /// On by default: the voice pack's terms ask for its performers to be credited wherever
    /// their clips are used, and the end of the video is where that travels with it.
    /// </remarks>
    public bool AddCreditsSlides { get; set; } = true;

    /// <summary>
    /// Leave a video out of the merge when no funscript shares its name.
    /// </summary>
    /// <remarks>
    /// On by default, unlike the rest of this file: merging a video nothing scripts was the
    /// old behaviour, but it puts a stretch of dead timeline in the middle of the output, and
    /// a folder that has one usually has it by accident.
    /// </remarks>
    public bool SkipVideosWithoutScripts { get; set; } = true;

    /// <summary>Which file extensions are treated as input videos.</summary>
    public List<string> VideoExtensions { get; set; } = [.. MediaFileScanner.VideoExtensions];

    // --- Application ---

    public bool RememberWindowBounds { get; set; } = true;

    public int WindowX { get; set; }
    public int WindowY { get; set; }
    public int WindowWidth { get; set; }
    public int WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>Show the list of views down the left of the window as icons alone.</summary>
    public bool MenuCollapsed { get; set; }

    /// <summary>
    /// Width of the side panel, as the splitter was last left. Stored rather than the splitter
    /// distance itself, which only means anything alongside the window width it was measured at.
    /// </summary>
    public int SidePanelWidth { get; set; } = DefaultSidePanelWidth;

    /// <summary>
    /// Height of the script viewer above the log, as its splitter was last left. The viewer
    /// shows the selected video's axes, so its height is about how many rows fit comfortably.
    /// </summary>
    public int ScriptViewerHeight { get; set; } = DefaultScriptViewerHeight;

    public const int DefaultScriptViewerHeight = 420;

    /// <summary>Shortest the script viewer may be dragged; below this a single axis row no longer fits.</summary>
    public const int MinScriptViewerHeight = 120;

    /// <summary>Point size of the job log's monospaced font.</summary>
    public float LogFontSize { get; set; } = 10F;

    public bool RefreshInputOnLaunch { get; set; } = true;

    /// <summary>Ask before a run overwrites an existing merged video or script.</summary>
    public bool WarnBeforeOverwrite { get; set; } = true;

    // --- Tools ---

    /// <summary>What the Sort Videos by Script tool was last set up with.</summary>
    public VideoSortSettings VideoSort { get; set; } = new();

    /// <summary>What the Bulk Operations tool was last set up with.</summary>
    public ScriptNameFixSettings NameFix { get; set; } = new();

    /// <summary>The player's folders and device.</summary>
    public PlayerSettings Player { get; set; } = new();

    /// <summary>
    /// A detached copy, so the options dialog can edit freely and Cancel can really cancel.
    /// </summary>
    public AppSettings Clone() {
        AppSettings copy = (AppSettings)MemberwiseClone();
        copy.VideoExtensions = [.. VideoExtensions];
        copy.VideoSort = VideoSort.Clone();
        copy.NameFix = NameFix.Clone();
        copy.Player = Player.Clone();

        return copy;
    }

    /// <summary>
    /// Repairs anything out of range or unusable, in place. Run after every load and again on
    /// OK, so neither a hand-edited settings file nor a stray dialog value can reach ffmpeg.
    /// </summary>
    public void Normalize() {
        var defaults = new AppSettings();

        InputFolder = Fallback(InputFolder, defaults.InputFolder);
        TempFolder = Fallback(TempFolder, defaults.TempFolder);
        OutputFolder = (OutputFolder ?? string.Empty).Trim();
        ConcatListFile = Fallback(ConcatListFile, defaults.ConcatListFile);
        ChapterMetadataFile = Fallback(ChapterMetadataFile, defaults.ChapterMetadataFile);
        AudioFolder = Fallback(AudioFolder, defaults.AudioFolder);

        FfmpegPath = Fallback(FfmpegPath, defaults.FfmpegPath);
        FfprobePath = Fallback(FfprobePath, defaults.FfprobePath);

        if (!ResolutionPattern.IsMatch(Fallback(TargetResolution, string.Empty))) {
            TargetResolution = defaults.TargetResolution;
        }

        TargetFps = Math.Clamp(TargetFps, 1, 240);
        MaxParallelEncodes = Math.Clamp(MaxParallelEncodes, 1, 16);
        Av1Quality = Math.Clamp(Av1Quality, 0, 63);
        H264Quality = Math.Clamp(H264Quality, 0, 63);

        NvencPreset = Fallback(NvencPreset, defaults.NvencPreset);
        Av1SoftwarePreset = Fallback(Av1SoftwarePreset, defaults.Av1SoftwarePreset);
        X264Preset = Fallback(X264Preset, defaults.X264Preset);

        AudioBitrate = Fallback(AudioBitrate, defaults.AudioBitrate);
        AudioChannels = Math.Clamp(AudioChannels, 1, 8);
        AudioSampleRate = Math.Clamp(AudioSampleRate, 8000, 192000);

        OutputName = MergeOptions.NormalizeOutputName(OutputName);

        // The floor is what bounds the gap. An axis travels at most 50 units per leg, so the
        // slowest speed still allowed puts the longest possible gap at 10 seconds; anything
        // lower would let a hand-edited settings file stall the output for minutes.
        MaxAxisSpeed = Math.Clamp(MaxAxisSpeed, 10, 1000);

        VideoExtensions = NormalizeExtensions(VideoExtensions) is { Count: > 0 } extensions
            ? extensions
            : defaults.VideoExtensions;

        LogFontSize = Math.Clamp(LogFontSize, 6F, 24F);

        // A settings file from before the tool existed, or one with "VideoSort": null in it.
        VideoSort ??= new VideoSortSettings();
        VideoSort.Normalize();

        NameFix ??= new ScriptNameFixSettings();
        NameFix.Normalize();

        Player ??= new PlayerSettings();
        Player.Normalize();

        // Only the floor is enforced here; the ceiling depends on how wide the window turned
        // out to be, so the layout clamps against that when it applies the width.
        if (SidePanelWidth < MinSidePanelWidth) SidePanelWidth = defaults.SidePanelWidth;
        if (ScriptViewerHeight < MinScriptViewerHeight) ScriptViewerHeight = defaults.ScriptViewerHeight;
    }

    /// <summary>
    /// Lowercased, dot-prefixed and de-duplicated, because that is the shape
    /// <see cref="MediaFileScanner.IsVideoFile"/> compares against.
    /// </summary>
    private static List<string> NormalizeExtensions(IEnumerable<string>? extensions) {
        if (extensions is null) return [];

        var seen = new List<string>();

        foreach (string raw in extensions) {
            if (string.IsNullOrWhiteSpace(raw)) continue;

            string extension = raw.Trim().ToLowerInvariant();
            if (!extension.StartsWith('.')) extension = "." + extension;

            if (extension.Length > 1 && !seen.Contains(extension)) seen.Add(extension);
        }

        return seen;
    }

    private static string Fallback(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}

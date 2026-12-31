using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace AttcksMergeTool.Services;

/// <summary>
/// A small picture of each video, taken with ffmpeg the first time it is wanted and kept on disk.
/// </summary>
public sealed class ThumbnailStore(string folder, IProcessRunner runner, Func<string> ffmpegPath)
{
    public const int Width = 320;
    public const int Height = 180;

    /// <summary>How far in the picture is taken, past any title or fade in.</summary>
    private const double Position = 0.2;

    /// <summary>Where it is taken instead when that one is all black or all white.</summary>
    private const double BlankPosition = 0.5;

    /// <summary>The time each frame of a preview is on show.</summary>
    public const int PreviewFrameMs = 100;

    private const string PreviewFolder = "Previews";
    private const int PreviewWidth = 240;
    private const int PreviewHeight = 135;
    private const int PreviewMoments = 5;
    private const double MomentSeconds = 0.8;

    /// <summary>Videos no picture could be taken of, not tried again until the next launch.</summary>
    private readonly ConcurrentDictionary<string, bool> _failed = new();

    /// <summary>Outside the app's folder, so that a new release does not make them all again.</summary>
    public static string DefaultFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AttcksMergeTool", "Thumbnails");

    /// <summary>Where the picture of a video is kept. A video that changes gets another.</summary>
    public string PathOf(string video, FileStamp? stamp) => FileOf(video, stamp, $"|{Position}", ".jpg");

    /// <summary>Where the moving preview of a video is kept: a folder of their own, as they are far larger.</summary>
    public string PreviewPathOf(string video, FileStamp? stamp) => Path.Combine(folder, PreviewFolder, Path.GetFileName(FileOf(video, stamp, "|preview", ".gif")));

    /// <summary>Where the first version of the library kept its pictures, most of them wrongly of the very first frame.</summary>
    private string FirstPathOf(string video, FileStamp? stamp) => FileOf(video, stamp, string.Empty, ".jpg");

    private string FileOf(string video, FileStamp? stamp, string kind, string extension) {
        string key = string.Create(CultureInfo.InvariantCulture, $"{video.ToUpperInvariant()}|{stamp?.Length}|{stamp?.WriteTicks}{kind}");
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32] + extension);
    }

    /// <summary>The picture's path, once it is there, or null when there is none to be had.</summary>
    public async Task<string?> EnsureAsync(string video, FileStamp? stamp, int? durationMs, CancellationToken cancellationToken = default) {
        string? path = await MakeAsync(video, PathOf(video, stamp), async unfinished => {
            double seconds = (durationMs ?? 0) / 1000.0;
            await TakeAsync(video, seconds * Position, unfinished, cancellationToken);

            // Past the end of what can be read, ffmpeg succeeds and writes nothing.
            if (!File.Exists(unfinished) && seconds > 0) await TakeAsync(video, 0, unfinished, cancellationToken);

            if (seconds > 0 && BlankPicture.IsBlank(unfinished)) await TakeInsteadAsync(video, seconds * BlankPosition, unfinished, cancellationToken);
        });

        if (path is not null) TryDelete(FirstPathOf(video, stamp));

        return path;
    }

    /// <summary>Takes the picture again at <paramref name="seconds"/>, keeping the one there is unless this one shows more.</summary>
    private async Task TakeInsteadAsync(string video, double seconds, string picture, CancellationToken cancellationToken) {
        string other = picture + ".half.jpg";

        try {
            await TakeAsync(video, seconds, other, cancellationToken);
            if (File.Exists(other) && !BlankPicture.IsBlank(other)) File.Move(other, picture, overwrite: true);
        } catch (ExternalToolException) {
            // The first one will do.
        } finally {
            TryDelete(other);
        }
    }

    /// <summary>
    /// The path of a short moving preview, once it is there, or null when there is none to be had:
    /// moments from along the video, or the start of one too short for that.
    /// </summary>
    public Task<string?> EnsurePreviewAsync(string video, FileStamp? stamp, int? durationMs, CancellationToken cancellationToken = default) =>
        MakeAsync(video, PreviewPathOf(video, stamp), unfinished => runner.RunAsync(ffmpegPath(), PreviewArguments(video, durationMs, unfinished), cancellationToken));

    private static List<string> PreviewArguments(string video, int? durationMs, string output) {
        double seconds = (durationMs ?? 0) / 1000.0;
        bool moments = seconds >= 15;
        int count = moments ? PreviewMoments : 1;
        double length = moments ? MomentSeconds : PreviewMoments * MomentSeconds;

        List<string> arguments = ["-v", "error", "-nostdin", "-filter_complex_threads", "1"];
        var filter = new StringBuilder();

        for (int i = 0; i < count; i++) {
            // From 10% to 82% in, clear of titles and credits.
            double start = moments ? seconds * (0.1 + (0.18 * i)) : 0;
            // From the keyframe before, which is near enough and several times as fast. On all threads,
            // unlike a picture, as the user is waiting for it.
            arguments.AddRange(["-noaccurate_seek", "-ss", Number(start), "-t", Number(length), "-i", video]);
            filter.Append(CultureInfo.InvariantCulture,
                $"[{i}:v:0]setpts=PTS-STARTPTS,trim=duration={Number(length)},fps={1000 / PreviewFrameMs},scale={PreviewWidth}:{PreviewHeight}:force_original_aspect_ratio=increase,crop={PreviewWidth}:{PreviewHeight},setsar=1,format=yuv420p[v{i}];");
        }

        for (int i = 0; i < count; i++) filter.Append(CultureInfo.InvariantCulture, $"[v{i}]");
        filter.Append(CultureInfo.InvariantCulture, $"concat=n={count}:v=1:a=0,split[a][b];[a]palettegen=max_colors=128[p];[b][p]paletteuse=dither=bayer:bayer_scale=4:diff_mode=rectangle");

        arguments.AddRange(["-filter_complex", filter.ToString(), "-an", "-sn", "-loop", "0", "-y", output]);

        return arguments;
    }

    /// <summary>The file at <paramref name="path"/>, made by <paramref name="make"/> if it is not there yet, or null.</summary>
    private async Task<string?> MakeAsync(string video, string path, Func<string, Task> make) {
        if (File.Exists(path)) return path;
        if (_failed.ContainsKey(path) || !File.Exists(video)) return null;

        // Made under another name, so one cut short is never taken for a whole one.
        string unfinished = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.part{Path.GetExtension(path)}");

        try {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await make(unfinished);

            if (File.Exists(unfinished)) {
                File.Move(unfinished, path, overwrite: true);
                return path;
            }
        } catch (Exception ex) when (ex is ExternalToolException or IOException or UnauthorizedAccessException
                                         or System.ComponentModel.Win32Exception or InvalidOperationException) {
            // Shown without one, unless another request for it got there first.
            if (File.Exists(path)) return path;
        } finally {
            TryDelete(unfinished);
        }

        _failed[path] = true;
        return null;
    }

    private Task TakeAsync(string video, double seconds, string output, CancellationToken cancellationToken) =>
        runner.RunAsync(ffmpegPath(), [
            "-v", "error", "-nostdin", "-threads", "1",
            "-ss", Number(seconds),
            "-i", video,
            "-frames:v", "1", "-an", "-sn",
            "-vf", $"scale={Width}:{Height}:force_original_aspect_ratio=increase,crop={Width}:{Height}",
            "-q:v", "4", "-y", output
        ], cancellationToken);

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private static void TryDelete(string path) {
        try {
            File.Delete(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Left behind; harmless.
        }
    }
}

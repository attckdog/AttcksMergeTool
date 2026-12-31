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

    /// <summary>Videos no picture could be taken of, not tried again until the next launch.</summary>
    private readonly ConcurrentDictionary<string, bool> _failed = new();

    /// <summary>Outside the app's folder, so that a new release does not make them all again.</summary>
    public static string DefaultFolder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AttcksMergeTool", "Thumbnails");

    /// <summary>Where the picture of a video is kept. A video that changes gets another.</summary>
    public string PathOf(string video, FileStamp? stamp) {
        string key = $"{video.ToUpperInvariant()}|{stamp?.Length}|{stamp?.WriteTicks}";
        return Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32] + ".jpg");
    }

    /// <summary>The picture's path, once it is there, or null when there is none to be had.</summary>
    public async Task<string?> EnsureAsync(string video, FileStamp? stamp, int? durationMs, CancellationToken cancellationToken = default) {
        string path = PathOf(video, stamp);
        if (File.Exists(path)) return path;
        if (_failed.ContainsKey(path) || !File.Exists(video)) return null;

        // Made under another name, so a picture cut short is never taken for a whole one.
        string unfinished = Path.Combine(folder, $"{Guid.NewGuid():N}.part.jpg");

        try {
            Directory.CreateDirectory(folder);

            double seconds = (durationMs ?? 0) / 1000.0 * Position;
            await TakeAsync(video, seconds, unfinished, cancellationToken);

            // Past the end of what can be read, ffmpeg succeeds and writes nothing.
            if (!File.Exists(unfinished) && seconds > 0) await TakeAsync(video, 0, unfinished, cancellationToken);

            if (File.Exists(unfinished)) {
                File.Move(unfinished, path, overwrite: true);
                return path;
            }
        } catch (Exception ex) when (ex is ExternalToolException or IOException or UnauthorizedAccessException
                                         or System.ComponentModel.Win32Exception or InvalidOperationException) {
            // Shown without a picture.
        } finally {
            TryDelete(unfinished);
        }

        _failed[path] = true;
        return null;
    }

    private Task TakeAsync(string video, double seconds, string output, CancellationToken cancellationToken) =>
        runner.RunAsync(ffmpegPath(), [
            "-v", "error", "-nostdin", "-threads", "1",
            "-ss", seconds.ToString("0.###", CultureInfo.InvariantCulture),
            "-i", video,
            "-frames:v", "1", "-an", "-sn",
            "-vf", $"scale={Width}:{Height}:force_original_aspect_ratio=increase,crop={Width}:{Height}",
            "-q:v", "4", "-y", output
        ], cancellationToken);

    private static void TryDelete(string path) {
        try {
            File.Delete(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Left behind; harmless.
        }
    }
}

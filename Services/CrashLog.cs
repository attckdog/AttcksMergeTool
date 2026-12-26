using AttcksMergeTool.Models;

namespace AttcksMergeTool.Services;

/// <summary>Keeps a record of unexpected errors in <c>crash.log</c>, beside the executable. Never throws.</summary>
public static class CrashLog
{
    public const string FileName = "crash.log";

    /// <summary>Past this the log is started again, so it cannot grow without end.</summary>
    private const long MaxBytes = 1_000_000;

    private static readonly Lock Gate = new();
    private static readonly HashSet<string> Seen = [];

    public static string FilePath { get; } = MergeOptions.ResolvePath(FileName);

    /// <summary>
    /// Appends <paramref name="exception"/>, once per run for the same error in the same place.
    /// Returns whether it was new.
    /// </summary>
    public static bool Write(string context, Exception exception) {
        lock (Gate) {
            if (!Seen.Add(exception.ToString())) return false;

            try {
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes) File.Delete(FilePath);

                File.AppendAllText(FilePath,
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  {context}{Environment.NewLine}{exception}{Environment.NewLine}{Environment.NewLine}");
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                // Nowhere left to report it.
            }

            return true;
        }
    }
}

using AttcksMergeTool.Services;
using AttcksMergeTool.UI;

namespace AttcksMergeTool;

internal static class Program
{
    [STAThread]
    private static void Main() {
        // Before any window exists, which is the only time the mode can be set.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => ReportUiError(e.Exception);

        // The app ends after this one whatever is done here, so it can only be recorded.
        AppDomain.CurrentDomain.UnhandledException += (_, e) => {
            if (e.ExceptionObject is Exception exception) CrashLog.Write("Fatal error", exception);
        };

        TaskScheduler.UnobservedTaskException += (_, e) => {
            CrashLog.Write("Background task", e.Exception);
            e.SetObserved();
        };

        ApplicationConfiguration.Initialize();

        // The parts the system draws - title bars, scrollbars, tick boxes, spin buttons - follow
        // this. Everything else takes its colours from Theme.
        Application.SetColorMode(SystemColorMode.Dark);
        Application.Run(new MainForm());
    }

    /// <summary>
    /// Records an error in the window code and says so, then carries on. The same error is only
    /// reported once: one in a timer would otherwise put up a message with every tick.
    /// </summary>
    private static void ReportUiError(Exception exception) {
        if (!CrashLog.Write("Window error", exception)) return;

        MessageBox.Show(
            $"Something went wrong: {exception.Message}\n\nYou can carry on, but restart the app if it misbehaves. "
            + $"Details, if they could be saved, are in:\n{CrashLog.FilePath}",
            "Attcks Funscript & Video Merger", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}

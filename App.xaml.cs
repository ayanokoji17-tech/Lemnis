using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Lemnis;

public partial class App : Application
{
    private static readonly string LogPath =
        Path.Combine(Path.GetTempPath(), "Lemnis-crash.log");

    public App()
    {
        DispatcherUnhandledException += (s, e) =>
        {
            Report("UI thread error", e.Exception, showDialog: !_shownErrorDialog);
            _shownErrorDialog = true;   // later errors are only logged, so one bad page never buries you in dialogs
            e.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            Report("Fatal error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            Report("Background task error", e.Exception, showDialog: false);
            e.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        StartupLog.Mark("OnStartup");
        // Installer hooks: register / unregister with Windows and exit without opening a window.
        if (e.Args.Any(a => string.Equals(a, "--unregister-default", StringComparison.OrdinalIgnoreCase)))
        {
            DefaultBrowser.Unregister();
            Shutdown(0);
            return;
        }
        if (e.Args.Any(a => string.Equals(a, "--register-default", StringComparison.OrdinalIgnoreCase)
                         || string.Equals(a, "--set-default", StringComparison.OrdinalIgnoreCase)))
        {
            DefaultBrowser.Register();
            if (e.Args.Any(a => string.Equals(a, "--set-default", StringComparison.OrdinalIgnoreCase)))
                DefaultBrowser.OpenWindowsSettings();
            Shutdown(0);
            return;
        }
        // One running window: later launches (a link clicked in another app) pass their URLs to it and exit.
        var launchUrls = ExternalLaunch.ExtractUrls(e.Args);
        if (!ExternalLaunch.TryBecomePrimary(launchUrls))
        {
            Shutdown(0);
            return;
        }

        base.OnStartup(e);
        try
        {
            var window = new Lemnis.MainWindow();
            this.MainWindow = window;
            ExternalLaunch.StartServer(urls => Lemnis.MainWindow.RouteExternal(urls));
            window.Show();
            if (launchUrls.Length > 0) window.HandleExternalUrls(launchUrls);
        }
        catch (Exception ex)
        {
            Report("Lemnis could not start", ex);
            Shutdown(1);
        }
    }

    private static string Describe(Exception? ex)
    {
        if (ex == null) return "Unknown error";
        var parts = new List<string>();
        for (var cur = ex; cur != null; cur = cur.InnerException)
            parts.Add(cur.GetType().Name + ": " + cur.Message);
        var root = ex;
        while (root.InnerException != null) root = root.InnerException;
        string where = root.StackTrace?.Split('\n').FirstOrDefault()?.Trim() ?? "";
        return string.Join(Environment.NewLine, parts) + (where.Length > 0 ? Environment.NewLine + where : "");
    }

    private static bool _shownErrorDialog;

    private static void Report(string where, Exception? ex, bool showDialog = true)
    {
        string details = ex?.ToString() ?? "(no exception details)";
        try
        {
            File.AppendAllText(LogPath,
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {where}{Environment.NewLine}{details}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }

        if (!showDialog) return;
        try
        {
            MessageBox.Show(
                where + ":" + Environment.NewLine + Environment.NewLine + Describe(ex)
                + Environment.NewLine + Environment.NewLine + "Full details saved to:" + Environment.NewLine + LogPath,
                "Lemnis", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch { }
    }
}

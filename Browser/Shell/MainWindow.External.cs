using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace Lemnis;

// Links from other apps, whole-window fullscreen (F11) and the "make default browser" UI.
public partial class MainWindow
{
    private readonly List<string> _pendingExternal = new();

    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>Links from other apps go to the window you are using (or any open one).</summary>
    public static void RouteExternal(string[] urls)
    {
        var app = Application.Current;
        if (app == null) return;
        app.Dispatcher.BeginInvoke(new Action(() =>
        {
            var w = AllWindows.FirstOrDefault(x => x.IsActive) ?? AllWindows.FirstOrDefault();
            w?.HandleExternalUrls(urls);
        }));
    }

    /// <summary>Called by App for launch arguments and by the pipe server for later launches. Safe from any thread.</summary>
    public void HandleExternalUrls(string[] urls)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            BringToFront();
            if (urls.Length == 0) return;
            if (!_ready) { _appOnlyStartup = urls.All(u => u.StartsWith(AppPrefix)); _pendingExternal.AddRange(urls); return; }
            _ = OpenExternalUrlsAsync(urls);
        }));
    }

    private void DrainExternalUrls()
    {
        if (_pendingExternal.Count == 0) return;
        var urls = _pendingExternal.ToArray();
        _pendingExternal.Clear();
        _ = OpenExternalUrlsAsync(urls);
    }

    private async Task OpenExternalUrlsAsync(IEnumerable<string> urls)
    {
        try
        {
            CloseOverlays();
            foreach (var url in urls)
            {
                if (TryRunLaunchCommand(url)) continue;   // MainWindow.JumpList.cs
                if (url.StartsWith(AppPrefix)) { OpenNewWindow(url.Substring(AppPrefix.Length)); continue; }   // MainWindow.InstallApp.cs
                // an untouched blank tab is reused, otherwise every link gets its own tab
                bool onBlank = _active != null && _current != null && !_active.IsPrivate
                               && _current.Tabs.Contains(_active) && string.IsNullOrEmpty(_active.Url);
                if (onBlank) await NavigateActiveAsync(url);
                else await AddTabAsync(url);
            }
            if (_appOnlyStartup) { _appOnlyStartup = false; WindowState = WindowState.Minimized; }   // started only for an installed app
        }
        catch (Exception ex)
        {
            ShowToast("Could not open the link: " + ex.Message);
        }
    }

    private void BringToFront()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero && IsIconic(hwnd)) ShowWindow(hwnd, 9);   // SW_RESTORE keeps the maximised state
            Show();
            Activate();
            if (hwnd != IntPtr.Zero) SetForegroundWindow(hwnd);
            Focus();
        }
        catch { }
    }

    // ---------------------------------------------------------------- F11

    private void ToggleWindowFullscreen()
    {
        if (KioskHandleF11()) return;   // MainWindow.Kiosk.cs
        bool enter = !_pageFullscreen;
        SetPageFullscreen(enter);
        if (enter) ShowToast("Full screen. Press F11 to leave", seconds: 2.5);
    }

    // ---------------------------------------------------------------- default browser

    private void MakeDefaultBrowser()
    {
        if (!DefaultBrowser.Register())
        {
            ShowToast("Could not register Lemnis with Windows");
            return;
        }
        if (DefaultBrowser.IsDefault()) { ShowToast("Lemnis is already your default browser"); return; }
        ShowToast("In Windows Settings, choose Lemnis for the web", seconds: 6);
        DefaultBrowser.OpenWindowsSettings();
    }

    /// <summary>Asks once, after setup, whether to become the default browser. Never nags again.</summary>
    private void OfferDefaultBrowserOnce()
    {
        if (_settings.DefaultBrowserAsked) return;
        if (DefaultBrowser.IsDefault()) { _settings.DefaultBrowserAsked = true; QueueSave(); return; }
        _settings.DefaultBrowserAsked = true;
        QueueSave();
        ShowToast("Make Lemnis your default browser?", MakeDefaultBrowser, "Set default", 12);
    }

    private void AddDefaultBrowserSettingsRow()
    {
        var btn = MakeDialogButton(DefaultBrowser.IsDefault() ? "Default browser: yes" : "Make default");
        btn.Click += (_, _) => MakeDefaultBrowser();
        AddRow("About", "default", "Default browser", "\uE774", "\uE774",
            "Make Lemnis your default browser",
            "Links from other apps open here. Windows asks you to confirm in Settings",
            btn, extraWords: "default browser links http https open pdf html");
    }
}

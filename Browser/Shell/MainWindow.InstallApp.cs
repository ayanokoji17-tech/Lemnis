using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Install site as app (0.14.54). Page menu "Install this site as an app…" / >installapp (>app): asks for a name and where
// to put shortcuts (Desktop, Start menu > "Lemnis Apps") and writes .lnk files that start
// Lemnis.exe --app=<address>. Launching one opens that address in its own small window (the extra-window
// type from MainWindow.Windows.cs); if Lemnis is already running the address is handed to it through the
// existing single-instance pipe (ExternalLaunch passes it on as "qbapp:<url>"). When Lemnis was started only
// for the app, the main window is minimised. Limits: the shortcut uses the Lemnis icon (not the site's), the
// app window has the normal back/forward/address bar, and it shares the first Space's cookies and logins.
public partial class MainWindow
{
    internal const string AppPrefix = "qbapp:";
    private bool _appOnlyStartup;

    private void InstallSiteAsApp()
    {
        string url = _active?.Url ?? "";
        if (!(url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
        { ShowToast("Open a website first, then install it as an app"); return; }
        string host = UrlUtil.HostOf(url);
        string title = (_active?.Title ?? "").Trim();
        if (title.Length == 0) title = host;

        var (bg, fg, card, subtle) = DialogColors();
        var head = new TextBlock { Text = "Install as an app", Foreground = fg, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        var note = new TextBlock { Text = host + " will open in its own window from a shortcut.", Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var name = new TextBox { Text = title.Length > 40 ? title.Substring(0, 40) : title, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 8) };
        var desk = new CheckBox { Content = "Desktop shortcut", IsChecked = true, Foreground = fg, Margin = new Thickness(0, 0, 0, 4) };
        var start = new CheckBox { Content = "Start menu shortcut", IsChecked = true, Foreground = fg, Margin = new Thickness(0, 0, 0, 10) };
        var ok = MakeDialogButton("Install");
        ok.IsDefault = true;
        var cancel = MakeDialogButton("Cancel");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 6, 0, 0);
        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (UIElement c in new UIElement[] { head, note, name, desk, start, ok, cancel }) panel.Children.Add(c);
        var win = new Window { Title = "Install as an app", Owner = this, Content = panel, Background = bg, Width = 360,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        bool go = false;
        ok.Click += (_, _) => { go = true; win.Close(); };
        win.ShowDialog();
        if (!go) return;

        string clean = new string(name.Text.Where(ch => !Path.GetInvalidFileNameChars().Contains(ch)).ToArray()).Trim();
        if (clean.Length == 0) clean = host;
        var made = new List<string>();
        try
        {
            if (desk.IsChecked == true) made.Add(MakeShortcut(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), clean, url));
            if (start.IsChecked == true)
                made.Add(MakeShortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Lemnis Apps"), clean, url));
            ShowToast(made.Count == 0 ? "Nothing selected" : "Installed \"" + clean + "\"");
        }
        catch (Exception ex) { ShowToast("Could not create the shortcut: " + ex.Message); }
    }

    private static string MakeShortcut(string folder, string name, string url)
    {
        Directory.CreateDirectory(folder);
        string exe = Environment.ProcessPath ?? "";
        if (exe.Length == 0) throw new InvalidOperationException("program path unknown");
        string path = Path.Combine(folder, name + ".lnk");
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows shortcuts are not available");
        dynamic shell = Activator.CreateInstance(shellType)!;
        dynamic lnk = shell.CreateShortcut(path);
        lnk.TargetPath = exe;
        lnk.Arguments = "\"--app=" + url + "\"";
        lnk.WorkingDirectory = Path.GetDirectoryName(exe) ?? "";
        lnk.IconLocation = exe + ",0";
        lnk.Description = name + " (Lemnis app)";
        lnk.Save();
        return path;
    }
}

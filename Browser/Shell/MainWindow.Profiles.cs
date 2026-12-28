using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Profiles (0.14.59). A profile is a whole separate data folder: settings, history, bookmarks, extensions, cookies and
// logins (engine folders), downloads list. "Default" is the old folder (%LOCALAPPDATA%\Lemnis); a named profile lives
// in %LOCALAPPDATA%\Lemnis\Users\<name>. Each profile is its own Lemnis process with its own window
// (single-instance lock and pipe are per profile), so Work and Personal can run side by side. Switching = starting
// the other profile (a new window); nothing in the current window changes. The profile is chosen at start with
// `Lemnis.exe --profile=Work` (or env QB_PROFILE); the window title shows it.
// Open: page menu "Profiles…", >profile / >profiles, Settings > General > Profiles. Profile folders are never deleted by the app
// (delete the folder by hand to remove one).
public partial class MainWindow
{
    private static string ProfileLabel => RunFlags.IsGuest ? "Guest" : RunFlags.ProfileName.Length == 0 ? "Default" : RunFlags.ProfileName;

    private static List<string> ProfileNames()
    {
        var list = new List<string> { "Default" };
        try
        {
            string users = Path.Combine(BrowserSettings.BaseDataDir, "Users");
            if (Directory.Exists(users))
                list.AddRange(Directory.GetDirectories(users).Select(d => Path.GetFileName(d)!).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
        }
        catch { }
        return list;
    }

    private void ApplyProfileTitle()
    {
        if (RunFlags.IsGuest) Title = "Lemnis · Guest (erased when closed)";
        else if (RunFlags.ProfileName.Length > 0) Title = "Lemnis · " + RunFlags.ProfileName;
    }

    private void OpenProfilesPanel()
    {
        ShowListPanel("Profiles",
            "Enter starts that profile in its own window · you are in: " + ProfileLabel,
            q =>
            {
                var items = ProfileNames()
                    .Where(n => q.Length == 0 || n.Contains(q, StringComparison.OrdinalIgnoreCase))
                    .Select(n => new PanelItem
                    {
                        Title = (string.Equals(n, ProfileLabel, StringComparison.OrdinalIgnoreCase) ? "● " : "   ") + n,
                        Subtitle = string.Equals(n, ProfileLabel, StringComparison.OrdinalIgnoreCase) ? "This window" : "Separate settings, logins, history and extensions",
                        Tag = n,
                    }).ToList();
                items.Add(new PanelItem { Title = "＋ New profile…", Subtitle = "For example Work or Personal", Tag = "\0new" });
                return items;
            },
            (it, _) =>
            {
                if (it.Tag is not string n) return;
                if (n == "\0new") { AskNewProfile(); return; }
                StartProfile(n);
            });
    }

    private void AskNewProfile()
    {
        var (bg, fg, _, subtle) = DialogColors();
        var head = new TextBlock { Text = "New profile", Foreground = fg, FontSize = 15, FontWeight = FontWeights.SemiBold };
        var note = new TextBlock { Text = "A separate browser with its own logins, history and settings. Use letters, numbers, spaces, - or _.", Foreground = subtle,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8) };
        var name = new TextBox { Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 10) };
        var ok = MakeDialogButton("Create and open");
        ok.IsDefault = true;
        var cancel = MakeDialogButton("Cancel");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 6, 0, 0);
        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (UIElement c in new UIElement[] { head, note, name, ok, cancel }) panel.Children.Add(c);
        var win = new Window { Title = "New profile", Owner = this, Content = panel, Background = bg, Width = 340,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        bool go = false;
        ok.Click += (_, _) => { go = true; win.Close(); };
        win.Loaded += (_, _) => name.Focus();
        win.ShowDialog();
        if (!go) return;
        string clean = RunFlags.CleanProfileName(name.Text);
        if (clean.Length == 0) { ShowToast("That profile name is not allowed"); return; }
        StartProfile(clean);
    }

    private void StartProfile(string name)
    {
        string clean = string.Equals(name, "Default", StringComparison.OrdinalIgnoreCase) ? "" : RunFlags.CleanProfileName(name);
        if (string.Equals(clean, RunFlags.ProfileName, StringComparison.OrdinalIgnoreCase)) { ShowToast("You are already in this profile"); return; }
        if (LaunchSelf("--profile=\"" + (clean.Length == 0 ? "Default" : clean) + "\""))
            ShowToast("Starting profile " + (clean.Length == 0 ? "Default" : clean) + "…");
    }

    /// <summary>Starts another Lemnis process with these arguments (also under `dotnet run`).</summary>
    private bool LaunchSelf(string args)
    {
        try
        {
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0) throw new InvalidOperationException("program path unknown");
            if (string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase))
                args = "\"" + Environment.GetCommandLineArgs()[0] + "\" " + args;
            Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false });
            return true;
        }
        catch (Exception ex) { ShowToast("Could not start: " + ex.Message); return false; }
    }

    partial void AddMoreSettingsRowsLater10()
    {
        var open = MakeDialogButton("Switch / new…");
        open.Click += (_, _) => OpenProfilesPanel();
        AddRow("General", "profiles", "Profiles", "\uE77B", "\uE77B",
            "Profiles", "Current: " + ProfileLabel + ". Each profile has its own logins, history, extensions and settings and opens in its own window",
            open, extraWords: "profile profiles work personal switch account user separate");
        AddMoreSettingsRowsLater11();
    }

    partial void AddMoreSettingsRowsLater11();
}

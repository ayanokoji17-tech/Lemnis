using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Clear browsing data (0.14.11): time range + what to delete. ">clear", page menu, Settings > Privacy.
public partial class MainWindow
{
    private void OpenClearDataDialog()
    {
        var (bg, fg, _, subtle) = DialogColors();
        var panel = new StackPanel { Margin = new Thickness(18) };
        var range = new ComboBox { Margin = new Thickness(0, 0, 0, 10) };
        foreach (var r in new[] { "Last hour", "Last 24 hours", "Last 7 days", "Last 4 weeks", "All time" }) range.Items.Add(r);
        range.SelectedIndex = 0;
        panel.Children.Add(range);

        CheckBox Box(string text, bool on)
        {
            var c = new CheckBox { Content = text, IsChecked = on, Foreground = fg, Margin = new Thickness(0, 3, 0, 3) };
            panel.Children.Add(c);
            return c;
        }
        var history = Box("Browsing history", true);
        var downloads = Box("Download list (files stay on disk)", false);
        var cookies = Box("Cookies and site data (signs you out)", false);
        var cache = Box("Cached images and files", true);
        var autofill = Box("Form autofill data", false);
        var perms = Box("Site permissions and allowed app links (all time)", false);
        if (_isolationActive)
            panel.Children.Add(new TextBlock { Text = "Only Spaces with a loaded tab are cleared.", Foreground = subtle, TextWrapping = TextWrapping.Wrap });

        var go = MakeDialogButton("Clear data");
        go.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(go);
        var win = new Window
        {
            Title = "Clear browsing data", Owner = this, Content = panel, Background = bg, Width = 360,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };

        go.Click += async (_, _) =>
        {
            go.IsEnabled = false;
            DateTime? since = range.SelectedIndex switch
            {
                0 => DateTime.Now.AddHours(-1), 1 => DateTime.Now.AddDays(-1),
                2 => DateTime.Now.AddDays(-7), 3 => DateTime.Now.AddDays(-28), _ => null,
            };
            CoreWebView2BrowsingDataKinds kinds = 0;
            if (history.IsChecked == true) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
            if (downloads.IsChecked == true) kinds |= CoreWebView2BrowsingDataKinds.DownloadHistory;
            if (cookies.IsChecked == true) kinds |= CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.AllDomStorage;
            if (cache.IsChecked == true) kinds |= CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage;
            if (autofill.IsChecked == true) kinds |= CoreWebView2BrowsingDataKinds.GeneralAutofill;
            bool resetPerms = perms.IsChecked == true;
            try
            {
                if (history.IsChecked == true) _settings.History.RemoveAll(h => since == null || h.VisitedAt >= since);
                if (downloads.IsChecked == true)
                    _settings.Downloads.RemoveAll(d => !_liveDownloads.ContainsKey(d) && (since == null || d.StartedAt >= since));
                if (resetPerms) _settings.AllowedProtocolSites.Clear();

                var profiles = AllTabsForEngine().Select(t => t.View.CoreWebView2?.Profile)
                    .OfType<CoreWebView2Profile>().GroupBy(p => p.ProfilePath).Select(g => g.First()).ToList();
                foreach (var p in profiles)
                {
                    if (kinds != 0)
                    {
                        if (since is DateTime from) await p.ClearBrowsingDataAsync(kinds, from, DateTime.Now);
                        else await p.ClearBrowsingDataAsync(kinds);
                    }
                    if (resetPerms)
                        foreach (var s in await p.GetNonDefaultPermissionSettingsAsync())
                            await p.SetPermissionStateAsync(s.PermissionKind, s.PermissionOrigin, CoreWebView2PermissionState.Default);
                }
                RefreshHistoryAndDownloadsUi();
                QueueSave();
                win.Close();
                ShowToast(profiles.Count == 0 && (kinds != 0 || resetPerms)
                    ? "Lists cleared. Open a web page, then run again to clear engine data"
                    : "Browsing data cleared");
            }
            catch (Exception ex)
            {
                go.IsEnabled = true;
                ShowToast("Could not clear: " + ex.Message);
            }
        };
        win.ShowDialog();
    }
}

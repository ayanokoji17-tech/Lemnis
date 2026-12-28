using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Storage and cache view (0.14.109, queue 7 item 87). Page menu "Storage and cache…" / >cache / >storage. Measures the folders of
// the current profile (cache: Cache, Code Cache, GPUCache, DawnCache, Service Worker\CacheStorage; site data: Local Storage,
// IndexedDB, Session Storage, Service Worker\Database, File System; everything else is counted as "other") and offers
// "Clear cache only" (disk cache + cache storage, keeps logins and settings) and "Clear cache and site data" (also cookies and
// DOM storage: you are signed out of sites). Sizes are measured in the background, so the window opens at once.
public partial class MainWindow
{
    private static long DirSize(string dir)
    {
        long n = 0;
        try
        {
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories))
                try { n += f.Length; } catch { }
        }
        catch { }
        return n;
    }

    private static string Mb(long b) => b < 1048576 ? (b / 1024) + " KB" : (b / 1048576.0).ToString("0.#") + " MB";

    private void OpenCacheTools()
    {
        var profile = _active?.View.CoreWebView2?.Profile ?? AllTabsForEngine().Select(t => t.View.CoreWebView2?.Profile).FirstOrDefault(p => p != null);
        if (profile == null) { ShowToast("Open a page first"); return; }
        string path = profile.ProfilePath;

        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = "Storage and cache", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Background = bg,
        };
        var info = new TextBlock { Text = "Measuring…", Foreground = fg, FontSize = 14, Margin = new Thickness(0, 0, 0, 14), MinWidth = 320, LineHeight = 22 };
        var note = new TextBlock { Text = "Cache is safe to clear: pages just load a little slower once. Site data includes logins kept by sites.",
            Foreground = subtle, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 340, Margin = new Thickness(0, 0, 0, 14) };
        var clearCache = MakeDialogButton("Clear cache only");
        var clearAll = MakeDialogButton("Clear cache and site data");
        var close = MakeDialogButton("Close"); close.IsCancel = true;
        clearAll.Margin = new Thickness(8, 0, 0, 0); close.Margin = new Thickness(8, 0, 0, 0);
        close.Click += (_, _) => win.Close();
        async Task Measure()
        {
            info.Text = "Measuring…";
            var (c, s, t) = await Task.Run(() =>
            {
                long cache = 0, site = 0;
                foreach (var d in new[] { path, Path.Combine(path, "Default") }.Distinct())
                {
                    foreach (var n in new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", Path.Combine("Service Worker", "CacheStorage") })
                        cache += DirSize(Path.Combine(d, n));
                    foreach (var n in new[] { "Local Storage", "IndexedDB", "Session Storage", Path.Combine("Service Worker", "Database"), "File System" })
                        site += DirSize(Path.Combine(d, n));
                }
                return (cache, site, DirSize(path));
            });
            info.Text = $"Cache: {Mb(c)}\nSite data: {Mb(s)}\nWhole profile: {Mb(t)}";
        }
        clearCache.Click += async (_, _) =>
        {
            try { await profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage); ShowToast("Cache cleared", seconds: 2.5); } catch { ShowToast("Could not clear the cache"); }
            await Measure();
        };
        clearAll.Click += async (_, _) =>
        {
            if (MessageBox.Show(win, "This also signs you out of websites. Continue?", "Clear site data", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
            try
            {
                await profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache | CoreWebView2BrowsingDataKinds.CacheStorage |
                    CoreWebView2BrowsingDataKinds.Cookies | CoreWebView2BrowsingDataKinds.AllDomStorage);
                ShowToast("Cache and site data cleared", seconds: 2.5);
            }
            catch { ShowToast("Could not clear the data"); }
            await Measure();
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(clearCache); row.Children.Add(clearAll); row.Children.Add(close);
        var col = new StackPanel { Margin = new Thickness(18) };
        col.Children.Add(info); col.Children.Add(note); col.Children.Add(row);
        win.Content = col;
        win.Loaded += async (_, _) => await Measure();
        win.ShowDialog();
    }
}

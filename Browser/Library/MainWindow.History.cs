using System.Windows.Media;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

public partial class MainWindow
{
        // ---------------------------------------------------------------- extended browser features

    private readonly ObservableCollection<string> _historyItems = new();
    private readonly List<string> _historyDisplayUrls = new();
    private readonly ObservableCollection<string> _downloadItems = new();
    private readonly ObservableCollection<string> _folderItems = new();

    private void InitExtendedFeatures()
    {
        RefreshHistoryAndDownloadsUi();
        RefreshPinFoldersUi();
        InitInfiniteFolders();
        ApplyNewTabWallpaper();
    }

    private void RefreshHistoryAndDownloadsUi()
    {
        try
        {
            _historyItems.Clear();
            _historyDisplayUrls.Clear();
            foreach (var h in _settings.History.TakeLast(80).Reverse())
            {
                _historyItems.Add($"{h.Title} — {h.Url}");
                _historyDisplayUrls.Add(h.Url);
            }

            _downloadItems.Clear();
            foreach (var d in _settings.Downloads.TakeLast(40).Reverse())
                _downloadItems.Add($"{d.FileName} ({d.Status}) — {d.Url}");
        }
        catch { }
    }

    private void RefreshPinFoldersUi()
    {
        try
        {
            _folderItems.Clear();
            foreach (var f in _settings.PinFolders)
            {
                if (IsInfinite(f))
                {
                    string state = !string.IsNullOrEmpty(f.LastError) ? "⚠ " + f.LastError
                        : f.UnreadCount + " unread of " + f.VisibleCount;
                    _folderItems.Add($"∞ {f.Name}  ·  {state}  ·  {f.FeedUrl}");
                }
                else
                    _folderItems.Add($"[Folder] {f.Name}");
            }
        }
        catch { }
    }

    private void RecordHistory(BrowserTab tab, string? title, string? url)
    {
        if (tab.IsPrivate) return;
        RecordHistoryCore(title, url);
    }

    /// <summary>Adds a history entry without the private-tab check (extra windows call this, MainWindow.Windows.cs).</summary>
    private void RecordHistoryCore(string? title, string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
            || IsHistoryUrl(url) || IsHistoryExcluded(url)) return;
        _settings.History.Add(new HistoryEntry
        {
            Title = string.IsNullOrWhiteSpace(title) ? url : title,
            Url = url,
            VisitedAt = DateTime.Now
        });
        if (_settings.History.Count > 5000)
            _settings.History.RemoveRange(0, _settings.History.Count - 5000);
        RefreshHistoryAndDownloadsUi();
        QueueSave();
    }

    private bool IsHistoryExcluded(string url)
    {
        string? target = NormalizeHistoryUrl(url);
        if (target is null || string.IsNullOrWhiteSpace(_settings.HistoryExcludedUrls)) return false;
        return _settings.HistoryExcludedUrls
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeHistoryUrl)
            .Any(excluded => string.Equals(excluded, target, StringComparison.Ordinal));
    }

    private static string? NormalizeHistoryUrl(string? url)
    {
        if (!Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            return null;
        return new UriBuilder(uri) { Fragment = "" }.Uri.AbsoluteUri;
    }

    public void PushClosedTabUrl(string? url)
    {
        if (_active?.IsPrivate == true) return;
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
        _settings.ClosedTabStack.Add(url);
        if (_settings.ClosedTabStack.Count > 30)
            _settings.ClosedTabStack.RemoveAt(0);
    }

    public async Task ReopenLastClosedTabAsync()
    {
        if (_settings.ClosedTabStack.Count == 0) return;
        string url = _settings.ClosedTabStack[^1];
        _settings.ClosedTabStack.RemoveAt(_settings.ClosedTabStack.Count - 1);
        await AddTabAsync(url);
    }

    public async Task ExportPageMarkdownAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        const string js = """
        (() => {
          const title = document.title || 'Page';
          const main = document.querySelector('article, main, [role="main"]') || document.body;
          const lines = ['# ' + title, ''];
          const nodes = main ? main.querySelectorAll('h1, h2, h3, p, li, pre, blockquote') : [];
          for (const el of nodes) {
            const t = (el.innerText || '').trim();
            if (!t) continue;
            const tag = el.tagName.toLowerCase();
            if (tag === 'h1') lines.push('# ' + t, '');
            else if (tag === 'h2') lines.push('## ' + t, '');
            else if (tag === 'h3') lines.push('### ' + t, '');
            else if (tag === 'li') lines.push('- ' + t);
            else if (tag === 'blockquote') lines.push('> ' + t, '');
            else if (tag === 'pre') lines.push('```', t, '```', '');
            else lines.push(t, '');
          }
          return lines.join('\n');
        })();
        """;
        try
        {
            string rawJson = await core.ExecuteScriptAsync(js);
            string md = JsonSerializer.Deserialize<string>(rawJson) ?? "";
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Lemnis Notes");
            Directory.CreateDirectory(folder);
            string safe = string.Concat((_active?.Title ?? "page").Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            if (string.IsNullOrWhiteSpace(safe)) safe = "page";
            string file = Path.Combine(folder, safe + ".md");
            File.WriteAllText(file, md, Encoding.UTF8);
            Clipboard.SetText(md);
            MessageBox.Show(this, $"Saved Markdown and copied to clipboard:\n{file}", "Markdown Export", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not export Markdown: " + ex.Message, "Lemnis", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public async Task CapturePageSnapshotAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Lemnis Captures");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, $"capture_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            using var fs = File.OpenWrite(file);
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            MessageBox.Show(this, $"Saved page screenshot:\n{file}", "Capture Page", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Capture failed: " + ex.Message, "Lemnis", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public async Task AdjustPageZoomAsync(double delta)
    {
        if (_active is null) return;
        string host = UrlUtil.HostOf(_active.Url);
        double current = host.Length > 0 && _settings.PageZoomByHost.TryGetValue(host, out var z) ? z : 1.0;
        double next = Math.Clamp(Math.Round((current + delta) * 100.0) / 100.0, 0.25, 3.0);
        if (host.Length > 0) _settings.PageZoomByHost[host] = next;
        if (_active.View.CoreWebView2 != null) _active.View.ZoomFactor = next;
        ShowToast($"Zoom {(int)Math.Round(next * 100)}%");
        QueueSave();
        await Task.CompletedTask;
    }

    public async Task ResetPageZoomAsync()
    {
        if (_active is null) return;
        string host = UrlUtil.HostOf(_active.Url);
        if (host.Length > 0) _settings.PageZoomByHost.Remove(host);
        if (_active.View.CoreWebView2 != null) _active.View.ZoomFactor = 1.0;
        ShowToast("Zoom 100%");
        QueueSave();
        await Task.CompletedTask;
    }

    public void ApplySavedZoom(BrowserTab tab)
    {
        string host = UrlUtil.HostOf(tab.Url);
        if (host.Length > 0 && _settings.PageZoomByHost.TryGetValue(host, out var z))
            tab.View.ZoomFactor = Math.Clamp(z, 0.25, 3.0);
        else
            tab.View.ZoomFactor = 1.0;
    }

    public void ApplyNewTabWallpaper()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_settings.NewTabWallpaperUrl) && File.Exists(_settings.NewTabWallpaperUrl))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(_settings.NewTabWallpaperUrl, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                Application.Current.Resources["NewTabWallpaperBrush"] = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill, Opacity = 1.0 };
                ClearBgButton.Visibility = Visibility.Visible;
                SettingsClearBgBtn.Visibility = Visibility.Visible;
                WallpaperInfoText.Text = Path.GetFileName(_settings.NewTabWallpaperUrl);
            }
            else
            {
                Application.Current.Resources["NewTabWallpaperBrush"] = Brushes.Transparent;
                ClearBgButton.Visibility = Visibility.Collapsed;
                SettingsClearBgBtn.Visibility = Visibility.Collapsed;
                WallpaperInfoText.Text = "No custom image selected";
            }
        }
        catch { }
    }

    public void ClearNewTabWallpaper()
    {
        _settings.NewTabWallpaperUrl = "";
        ApplyNewTabWallpaper();
        QueueSave();
    }

    public void PickNewTabWallpaper()
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose background image",
                Filter = "Image files (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                _settings.NewTabWallpaperUrl = dlg.FileName;
                ApplyNewTabWallpaper();
                QueueSave();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not load background image: " + ex.Message, "Lemnis", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}

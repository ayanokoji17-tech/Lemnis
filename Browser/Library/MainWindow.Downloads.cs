using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Download controls (0.14.10).
//  - Every download keeps its live CoreWebView2DownloadOperation while it runs (_liveDownloads), so the Downloads window
//    (Ctrl+Shift+J, page menu, >downloads) can Pause / Resume / Cancel it, show progress, Open the file or Show it in its folder.
//  - Settings > General > Downloads: download folder (Profile.DefaultDownloadFolderPath, applied to every profile in
//    ApplyDownloadSettings) and "Ask where to save each file" (Save As dialog through the DownloadStarting deferral).
//  - WebView2's own download flyout is left on; this window is the full list.
public partial class MainWindow
{
    private readonly Dictionary<DownloadEntry, CoreWebView2DownloadOperation> _liveDownloads = new();
    private Window? _downloadsWindow;
    private Action? _refreshDownloadsWindow;

    private void ApplyDownloadSettings(CoreWebView2 core)
    {
        try
        {
            string folder = _settings.DownloadFolder;
            if (!string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder))
                core.Profile.DefaultDownloadFolderPath = folder;
        }
        catch { }
    }

    private void ApplyDownloadSettingsToAllTabs()
    {
        foreach (var t in AllTabsForEngine())
            if (t.View.CoreWebView2 is { } c) ApplyDownloadSettings(c);
    }

    private static string DefaultDownloadsDir() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    private string CurrentDownloadFolder() =>
        !string.IsNullOrWhiteSpace(_settings.DownloadFolder) && Directory.Exists(_settings.DownloadFolder)
            ? _settings.DownloadFolder
            : DefaultDownloadsDir();

    private void HandleDownloadStarting(CoreWebView2DownloadStartingEventArgs e)
    {
        try
        {
            var op = e.DownloadOperation;
            if (_settings.AskWhereToSave)
            {
                var deferral = e.GetDeferral();
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        string suggested = e.ResultFilePath;
                        var dlg = new Microsoft.Win32.SaveFileDialog
                        {
                            FileName = Path.GetFileName(suggested),
                            InitialDirectory = Path.GetDirectoryName(suggested) ?? CurrentDownloadFolder(),
                            Title = "Save download",
                            OverwritePrompt = true,
                        };
                        string ext = Path.GetExtension(suggested);
                        dlg.Filter = string.IsNullOrEmpty(ext) ? "All files|*.*" : $"{ext.TrimStart('.').ToUpperInvariant()} file|*{ext}|All files|*.*";
                        if (dlg.ShowDialog(this) == true)
                        {
                            e.ResultFilePath = dlg.FileName;
                            e.Handled = true;   // we chose the path, no second prompt
                            TrackDownload(op, dlg.FileName);
                        }
                        else
                        {
                            e.Cancel = true;
                        }
                    }
                    catch
                    {
                        TrackDownload(op, e.ResultFilePath);
                    }
                    finally
                    {
                        deferral.Complete();
                    }
                }));
                return;
            }
            TrackDownload(op, e.ResultFilePath);
        }
        catch { }
    }

    private void TrackDownload(CoreWebView2DownloadOperation op, string path)
    {
        string name = Path.GetFileName(path);
        if (string.IsNullOrWhiteSpace(name)) name = "download";
        var entry = new DownloadEntry
        {
            FileName = name,
            FilePath = path,
            Url = op.Uri,
            StartedAt = DateTime.Now,
            Status = "Downloading",
            TotalBytes = (long)(op.TotalBytesToReceive ?? 0),
        };
        _settings.Downloads.Add(entry);
        if (_settings.Downloads.Count > 100)
            _settings.Downloads.RemoveRange(0, _settings.Downloads.Count - 100);
        _liveDownloads[entry] = op;
        StartIslandDownloadWatch();   // MainWindow.Island.cs: progress in the notch

        DateTime lastUi = DateTime.MinValue;
        op.BytesReceivedChanged += (_, _) =>
        {
            entry.ReceivedBytes = op.BytesReceived;
            if (op.TotalBytesToReceive is ulong tot) entry.TotalBytes = (long)tot;
            if ((DateTime.UtcNow - lastUi).TotalMilliseconds < 500) return;   // the window polls too; keep the UI thread free
            lastUi = DateTime.UtcNow;
            _refreshDownloadsWindow?.Invoke();
        };
        op.StateChanged += (_, _) =>
        {
            Dispatcher.BeginInvoke(() =>
            {
                switch (op.State)
                {
                    case CoreWebView2DownloadState.Completed:
                        entry.Status = "Completed";
                        entry.FilePath = op.ResultFilePath;
                        entry.FileName = Path.GetFileName(op.ResultFilePath);
                        entry.ReceivedBytes = op.BytesReceived;
                        _liveDownloads.Remove(entry);
                        _dlLastDone = entry;
                        _dlDoneUntil = DateTime.UtcNow.AddSeconds(10);
                        ShowToast($"Downloaded {entry.FileName}", () => OpenDownloadedFile(entry), "Open", seconds: 6);
                        _ = ScanDownloadAsync(entry);   // MainWindow.DownloadScan.cs
                        break;
                    case CoreWebView2DownloadState.Interrupted:
                        entry.Status = op.InterruptReason == CoreWebView2DownloadInterruptReason.UserCanceled
                            ? "Canceled"
                            : op.CanResume ? "Paused" : "Failed (" + op.InterruptReason + ")";
                        if (!op.CanResume) _liveDownloads.Remove(entry);
                        break;
                    default:
                        if (entry.Status != "Paused") entry.Status = "Downloading";
                        break;
                }
                RefreshIsland();
                if (_liveDownloads.Count > 0 || DateTime.UtcNow < _dlDoneUntil) StartIslandDownloadWatch();
                try { RefreshHistoryAndDownloadsUi(); } catch { }
                _refreshDownloadsWindow?.Invoke();
                QueueSave();
            });
        };
        try { RefreshHistoryAndDownloadsUi(); } catch { }
        _refreshDownloadsWindow?.Invoke();
        QueueSave();
        ShowToast($"Downloading {name}…", OpenDownloadsWindow, "Show", seconds: 4);
    }

    private string PathOf(DownloadEntry d) =>
        !string.IsNullOrEmpty(d.FilePath) ? d.FilePath : Path.Combine(DefaultDownloadsDir(), d.FileName ?? "");

    private void OpenDownloadedFile(DownloadEntry d)
    {
        string f = PathOf(d);
        if (!File.Exists(f)) { ShowToast("The file was moved or deleted"); return; }
        try { Process.Start(new ProcessStartInfo(f) { UseShellExecute = true }); }
        catch { ShowToast("Windows could not open this file"); }
    }

    private void ShowDownloadInFolder(DownloadEntry d)
    {
        try
        {
            string f = PathOf(d);
            var psi = File.Exists(f)
                ? new ProcessStartInfo("explorer.exe", "/select,\"" + f + "\"")
                : new ProcessStartInfo("explorer.exe", "\"" + (Path.GetDirectoryName(f) is { } dir && Directory.Exists(dir) ? dir : CurrentDownloadFolder()) + "\"");
            psi.UseShellExecute = true;
            Process.Start(psi);
        }
        catch { }
    }

    private static string Size(long b) =>
        b <= 0 ? "" : b < 1024 ? $"{b} B" : b < 1024 * 1024 ? $"{b / 1024.0:0} KB" : b < 1024L * 1024 * 1024 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1073741824.0:0.00} GB";

    private string StatusLine(DownloadEntry d)
    {
        string bytes = d.TotalBytes > 0 && d.Status != "Completed"
            ? $"{Size(d.ReceivedBytes)} of {Size(d.TotalBytes)} ({100.0 * d.ReceivedBytes / Math.Max(1, d.TotalBytes):0}%)"
            : Size(d.Status == "Completed" ? Math.Max(d.ReceivedBytes, d.TotalBytes) : d.ReceivedBytes);
        string status = d.Status == "Completed" && !File.Exists(PathOf(d)) ? "Deleted" : d.Status;
        return string.Join(" · ", new[] { status, bytes, d.StartedAt.ToString("g") }.Where(x => !string.IsNullOrEmpty(x)));
    }

    private void OpenDownloadsWindow()
    {
        if (_downloadsWindow != null) { _downloadsWindow.Activate(); return; }

        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = "Downloads · Lemnis",
            Width = 640,
            Height = 560,
            MinWidth = 420,
            MinHeight = 300,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Foreground = fg,
            Icon = Icon,
            FontFamily = FontFamily,
            ShowInTaskbar = false,
        };
        _downloadsWindow = win;

        var root = new DockPanel { Margin = new Thickness(12) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var search = new TextBox { Padding = new Thickness(8, 5, 8, 5), ToolTip = "Search downloads" };
        var openFolder = MakeDialogButton("Open folder");
        var clear = MakeDialogButton("Clear list");
        openFolder.Margin = new Thickness(8, 0, 0, 0);
        clear.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(openFolder, Dock.Right);
        top.Children.Add(clear);
        top.Children.Add(openFolder);
        top.Children.Add(search);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var list = new StackPanel();
        var scroll = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        root.Children.Add(scroll);
        win.Content = root;

        void Build()
        {
            list.Children.Clear();
            string q = search.Text.Trim();
            var items = Enumerable.Reverse(_settings.Downloads)
                .Where(d => q.Length == 0 || (d.FileName ?? "").Contains(q, StringComparison.OrdinalIgnoreCase) || (d.Url ?? "").Contains(q, StringComparison.OrdinalIgnoreCase))
                .Take(200).ToList();
            if (items.Count == 0)
            {
                list.Children.Add(new TextBlock { Text = q.Length == 0 ? "No downloads yet" : "Nothing matches", Foreground = subtle, Margin = new Thickness(4, 10, 0, 0) });
                return;
            }
            foreach (var d in items) list.Children.Add(BuildDownloadRow(d, card, subtle, Build));
        }

        // progress text changes often; rebuilding a few dozen rows twice a second is cheap and only while the window is open
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => { if (_liveDownloads.Count > 0) Build(); };
        _refreshDownloadsWindow = () => Dispatcher.BeginInvoke(Build);
        search.TextChanged += (_, _) => Build();
        openFolder.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + CurrentDownloadFolder() + "\"") { UseShellExecute = true }); } catch { }
        };
        clear.Click += (_, _) =>
        {
            _settings.Downloads.RemoveAll(d => !_liveDownloads.ContainsKey(d));   // running downloads stay
            QueueSave();
            try { RefreshHistoryAndDownloadsUi(); } catch { }
            Build();
        };
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        win.Closed += (_, _) => { timer.Stop(); _downloadsWindow = null; _refreshDownloadsWindow = null; };

        Build();
        timer.Start();
        win.Show();
        search.Focus();
    }

    private FrameworkElement BuildDownloadRow(DownloadEntry d, Brush card, Brush subtle, Action rebuild)
    {
        var border = new Border { Background = card, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
        var row = new DockPanel();
        border.Child = row;

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);

        Button Btn(string text, Action a)
        {
            var b = MakeDialogButton(text);
            b.Margin = new Thickness(6, 0, 0, 0);
            b.Padding = new Thickness(9, 3, 9, 3);
            b.Click += (_, _) => { a(); rebuild(); };
            return b;
        }

        if (_liveDownloads.TryGetValue(d, out var op))
        {
            try
            {
                if (op.State == CoreWebView2DownloadState.InProgress && d.Status == "Paused")
                {
                    // WebView2 keeps State = InProgress while paused, so the paused flag lives in the entry
                    buttons.Children.Add(Btn("Resume", () => { try { op.Resume(); d.Status = "Downloading"; } catch { ShowToast("This download cannot be resumed"); } }));
                    buttons.Children.Add(Btn("Cancel", () => { try { op.Cancel(); } catch { } }));
                }
                else if (op.State == CoreWebView2DownloadState.InProgress)
                {
                    buttons.Children.Add(Btn("Pause", () => { try { op.Pause(); d.Status = "Paused"; } catch { } }));
                    buttons.Children.Add(Btn("Cancel", () => { try { op.Cancel(); } catch { } }));
                }
                else if (op.State == CoreWebView2DownloadState.Interrupted && op.CanResume)
                {
                    buttons.Children.Add(Btn("Resume", () => { try { op.Resume(); d.Status = "Downloading"; } catch { ShowToast("This download cannot be resumed"); } }));
                    buttons.Children.Add(Btn("Cancel", () => { try { op.Cancel(); } catch { } _liveDownloads.Remove(d); d.Status = "Canceled"; QueueSave(); }));
                }
            }
            catch { _liveDownloads.Remove(d); }
        }
        else if (d.Status == "Completed" && File.Exists(PathOf(d)))
        {
            buttons.Children.Add(Btn("Open", () => OpenDownloadedFile(d)));
            buttons.Children.Add(Btn("Show in folder", () => ShowDownloadInFolder(d)));
        }
        if (!_liveDownloads.ContainsKey(d))
        {
            buttons.Children.Add(Btn("✕", () =>
            {
                _settings.Downloads.Remove(d);
                QueueSave();
                try { RefreshHistoryAndDownloadsUi(); } catch { }
            }));
        }

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(d.FileName) ? d.Url : d.FileName, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = StatusLine(d), Foreground = subtle, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
        if (_liveDownloads.ContainsKey(d) && d.TotalBytes > 0)
            text.Children.Add(new ProgressBar { Height = 4, Margin = new Thickness(0, 5, 0, 0), Maximum = d.TotalBytes, Value = Math.Min(d.ReceivedBytes, d.TotalBytes) });
        text.Children.Add(new TextBlock { Text = d.Url, Foreground = subtle, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = d.Url });
        row.Children.Add(text);
        return border;
    }

    /// <summary>Settings > General > Downloads rows (called from the settings builder).</summary>
    private void AddDownloadSettingsRows()
    {
        var folderPanel = new DockPanel();
        var folderText = new TextBlock { Text = CurrentDownloadFolder(), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) };
        var change = MakeDialogButton("Change…");
        var reset = MakeDialogButton("Default");
        reset.Margin = new Thickness(6, 0, 0, 0);
        DockPanel.SetDock(reset, Dock.Right);
        DockPanel.SetDock(change, Dock.Right);
        folderPanel.Children.Add(reset);
        folderPanel.Children.Add(change);
        folderPanel.Children.Add(folderText);
        change.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Download folder", InitialDirectory = CurrentDownloadFolder() };
            if (dlg.ShowDialog(this) != true) return;
            _settings.DownloadFolder = dlg.FolderName;
            folderText.Text = CurrentDownloadFolder();
            ApplyDownloadSettingsToAllTabs();
            QueueSave();
        };
        reset.Click += (_, _) =>
        {
            _settings.DownloadFolder = "";
            folderText.Text = CurrentDownloadFolder();
            ShowToast("Restart Lemnis to go back to the default folder");
            QueueSave();
        };
        AddRow("General", "downloads", "Downloads", "\uE896", "\uE8B7",
            "Download folder", "Where downloaded files are saved",
            folderPanel, wide: true, extraWords: "download folder location save path");

        var ask = new CheckBox { IsChecked = _settings.AskWhereToSave };
        _settingsControlRefreshers.Add(() => ask.IsChecked = _settings.AskWhereToSave);
        ask.Checked += (_, _) => { _settings.AskWhereToSave = true; QueueSave(); };
        ask.Unchecked += (_, _) => { _settings.AskWhereToSave = false; QueueSave(); };
        AddRow("General", "downloads", "Downloads", "\uE896", "\uE896",
            "Ask where to save each file", "Shows a Save As dialog before every download",
            ask, extraWords: "download ask save as prompt location");
    }
}

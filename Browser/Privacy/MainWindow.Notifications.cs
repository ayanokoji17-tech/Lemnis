using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Web notifications (100% local): sites show in Lemnis's own non-focus-stealing toast stack while the browser is open.
// Permission prompts use our own Allow/Block dialog and remember the choice per profile (never in Private tabs).
// Background push while Lemnis is closed is NOT supported (that would require a push service).
public partial class MainWindow
{
    private sealed class ToastNotifItem
    {
        public CoreWebView2Notification Notif = null!;
        public BrowserTab Tab = null!;
        public DateTime Added = DateTime.UtcNow;
        public string Title = "";
        public string Body = "";
        public string Host = "";
    }

    private readonly List<ToastNotifItem> _webToasts = new();
    private Window? _webToastWin;
    private StackPanel? _webToastPanel;
    private DispatcherTimer? _webToastTimer;

    private void WireNotificationEvents(BrowserTab tab, CoreWebView2 core)
    {
        core.NotificationReceived += (s, e) =>
        {
            CoreWebView2Notification? n = null;
            try { n = e.Notification; e.Handled = true; } catch { }
            if (n == null) return;

            bool suppressed = !_settings.NotificationsEnabled || _settings.NotificationsDoNotDisturb || _settings.FocusMode;
            if (suppressed)
            {
                try { n.ReportShown(); } catch { }
                try { n.ReportClosed(); } catch { }
                return;
            }

            try
            {
                n.ReportShown();
                string host = UrlUtil.HostOf(tab.Url);
                string tag = "";
                try { tag = n.Tag ?? ""; } catch { }
                if (tag.Length > 0)
                    _webToasts.RemoveAll(x => x.Tab == tab && x.Notif.Tag == tag);
                var item = new ToastNotifItem
                {
                    Notif = n,
                    Tab = tab,
                    Title = SafeNotifText(() => n.Title, "Notification"),
                    Body = SafeNotifText(() => n.Body, ""),
                    Host = host,
                };
                _webToasts.Add(item);
                n.CloseRequested += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    _webToasts.Remove(item);
                    RebuildWebToastStack();
                }));
                RebuildWebToastStack();
            }
            catch { }
        };
    }

    private static string SafeNotifText(Func<string?> get, string fallback)
    {
        try
        {
            string s = get() ?? "";
            s = s.Replace("\r", " ").Replace("\n", " ").Trim();
            return s.Length > 0 ? (s.Length > 220 ? s.Substring(0, 217) + "…" : s) : fallback;
        }
        catch { return fallback; }
    }

    private void RebuildWebToastStack()
    {
        try
        {
            _webToastWin?.Close();
            _webToastWin = null;
            _webToastTimer?.Stop();
            if (_webToasts.Count == 0) return;

            var (bg, fg, card, subtle) = DialogColors();
            var panel = new StackPanel { Width = 340 };
            foreach (var item in _webToasts.TakeLast(4).ToList())
            {
                var captured = item;
                var cardBorder = new Border
                {
                    Background = card,
                    BorderBrush = subtle,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(12, 10, 12, 10),
                    Margin = new Thickness(0, 0, 0, 8),
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "Click to open the site",
                };
                var col = new StackPanel();
                var topRow = new DockPanel();
                var closeBtn = new Button
                {
                    Content = "✕",
                    FontSize = 11,
                    Padding = new Thickness(5, 0, 5, 0),
                    Background = Brushes.Transparent,
                    Foreground = subtle,
                    BorderThickness = new Thickness(0),
                    Focusable = false,
                    Cursor = System.Windows.Input.Cursors.Hand,
                    ToolTip = "Dismiss",
                };
                DockPanel.SetDock(closeBtn, Dock.Right);
                closeBtn.Click += (_, ev) =>
                {
                    ev.Handled = true;
                    try { captured.Notif.ReportClosed(); } catch { }
                    _webToasts.Remove(captured);
                    RebuildWebToastStack();
                };
                topRow.Children.Add(closeBtn);
                topRow.Children.Add(new TextBlock { Text = item.Host.Length > 0 ? item.Host : "Website notification", FontSize = 10.5, Foreground = subtle, VerticalAlignment = VerticalAlignment.Center });
                col.Children.Add(topRow);
                col.Children.Add(new TextBlock { Text = item.Title, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = fg, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 2) });
                if (item.Body.Length > 0)
                    col.Children.Add(new TextBlock { Text = item.Body, FontSize = 11.5, Foreground = fg, Opacity = 0.88, TextWrapping = TextWrapping.Wrap });
                cardBorder.Child = col;
                cardBorder.MouseLeftButtonUp += async (_, _) =>
                {
                    try { captured.Notif.ReportClicked(); } catch { }
                    _webToasts.Remove(captured);
                    RebuildWebToastStack();
                    await OpenNotifTabAsync(captured.Tab);
                };
                panel.Children.Add(cardBorder);
            }

            var win = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                SizeToContent = SizeToContent.WidthAndHeight,
                Content = panel,
            };
            _webToastPanel = panel;
            _webToastWin = win;
            PositionWebToastStack(win);
            win.Show();
            PositionWebToastStack(win);

            _webToastTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _webToastTimer.Tick -= WebToastTimer_Tick;
            _webToastTimer.Tick += WebToastTimer_Tick;
            _webToastTimer.Start();
        }
        catch { }
    }

    private void WebToastTimer_Tick(object? sender, EventArgs e)
    {
        try
        {
            bool changed = false;
            foreach (var item in _webToasts.ToList())
            {
                bool needsInteraction = false;
                try { needsInteraction = item.Notif.RequiresInteraction; } catch { }
                if (!needsInteraction && (DateTime.UtcNow - item.Added).TotalSeconds > 18)
                {
                    try { item.Notif.ReportClosed(); } catch { }
                    _webToasts.Remove(item);
                    changed = true;
                }
            }
            if (_webToasts.Count == 0)
            {
                _webToastTimer?.Stop();
                try { _webToastWin?.Close(); } catch { }
                _webToastWin = null;
            }
            else if (changed) RebuildWebToastStack();
            else if (_webToastWin != null) PositionWebToastStack(_webToastWin);
        }
        catch { }
    }

    private static void PositionWebToastStack(Window win)
    {
        try
        {
            var area = SystemParameters.WorkArea;
            win.UpdateLayout();
            double w = win.ActualWidth > 0 ? win.ActualWidth : 340;
            double h = win.ActualHeight > 0 ? win.ActualHeight : 200;
            win.Left = area.Right - w - 16;
            win.Top = area.Bottom - h - 16;
        }
        catch { }
    }

    private async Task OpenNotifTabAsync(BrowserTab tab)
    {
        if (tab.Closed) return;
        try
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            int idx = -1;
            for (int i = 0; i < _spaces.Count; i++)
                if (_spaces[i].Name == tab.SpaceName) { idx = i; break; }
            if (idx >= 0 && _current != _spaces[idx])
                await SwitchSpaceIndexAsync(idx);
            await ActivateTabAsync(tab);
        }
        catch { }
    }

    private bool AskNotificationPermission(string origin, string host, bool isPrivate, out bool remember)
    {
        remember = !isPrivate;
        var (bg, fg, card, subtle) = DialogColors();
        bool allow = false;
        var win = new Window
        {
            Title = "Notification permission",
            Width = 420,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Foreground = fg,
            ShowInTaskbar = false,
        };
        if (IsLoaded) win.Owner = this;
        var col = new StackPanel { Margin = new Thickness(18) };
        col.Children.Add(new TextBlock { Text = host + " wants to send notifications", FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = fg, TextWrapping = TextWrapping.Wrap });
        col.Children.Add(new TextBlock
        {
            Text = (isPrivate ? "Private tab: the choice is not saved after closing. " : "You can change this later in Settings > Privacy > Site permissions. ") + origin,
            FontSize = 11.5,
            Foreground = subtle,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 8, 0, 14),
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var allowBtn = MakeDialogButton("Allow");
        allowBtn.MinWidth = 84;
        allowBtn.Margin = new Thickness(0, 0, 8, 0);
        var blockBtn = MakeDialogButton("Block");
        blockBtn.MinWidth = 84;
        blockBtn.IsCancel = true;
        allowBtn.Click += (_, _) => { allow = true; win.DialogResult = true; win.Close(); };
        blockBtn.Click += (_, _) => { allow = false; win.Close(); };
        row.Children.Add(allowBtn);
        row.Children.Add(blockBtn);
        col.Children.Add(row);
        win.Content = col;
        win.ShowDialog();
        return allow;
    }

    private void ToggleDoNotDisturb()
    {
        _settings.NotificationsDoNotDisturb = !_settings.NotificationsDoNotDisturb;
        QueueSave();
        RefreshSettingsControlValues();
        ShowToast(_settings.NotificationsDoNotDisturb ? "Do Not Disturb on — notifications are silenced" : "Do Not Disturb off — notifications will show");
    }

    private void OpenNotificationSettings()
    {
        CloseOverlays();
        ShowOverlay(SettingsOverlay);
        SelectSettingsPage("Privacy");
    }

    private void AddNotificationSettingsRows()
    {
        AddRow("Privacy", "notifications", "Notifications", "\uE7E7", "\uE7E7",
            "Show site notifications", "Show notifications from sites you allowed using Lemnis's own local notification cards (works while Lemnis is open; no push server needed)",
            SettingCheck(() => _settings.NotificationsEnabled, v => _settings.NotificationsEnabled = v),
            extraWords: "notifications alerts push toast banner site permission");

        AddRow("Privacy", "notifications", "Notifications", "\uE7E7", "\uE71E",
            "Do Not Disturb (silence notifications)", "Pause site notification pop-ups until you turn this off (Focus mode also silences them)",
            SettingCheck(() => _settings.NotificationsDoNotDisturb, v => _settings.NotificationsDoNotDisturb = v),
            extraWords: "dnd do not disturb quiet silence notifications mute focus");

        var dndBtn = MakeDialogButton("Toggle");
        dndBtn.Click += (_, _) => ToggleDoNotDisturb();
        var permBtn = MakeDialogButton("Manage sites");
        permBtn.Margin = new Thickness(8, 0, 0, 0);
        permBtn.Click += (_, _) => _ = ShowPermissionsPanelAsync();
        var btnPanel = new StackPanel { Orientation = Orientation.Horizontal };
        btnPanel.Children.Add(dndBtn);
        btnPanel.Children.Add(permBtn);
        AddRow("Privacy", "notifications", "Notifications", "\uE7E7", "\uE713",
            "Notification controls", "Sites can only notify after you click Allow in Lemnis's permission dialog. Manage or reset allowed/blocked sites here.",
            btnPanel, wide: true, extraWords: "notification permission allow block reset push");
    }
}

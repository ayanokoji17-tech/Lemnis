using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Tab hover previews: a borderless, non-activating floating card showing the tab's cached screenshot (or title/address
// fallback for background/sleeping tabs), plus middle-click-to-close on every tab strip. Screenshots are held only in
// memory for non-private tabs and never written to disk.
public partial class MainWindow
{
    private readonly Dictionary<BrowserTab, BitmapSource> _tabThumbs = new();
    private Window? _hoverPreviewWin;
    private DispatcherTimer? _hoverPreviewTimer;
    private BrowserTab? _hoverPreviewTab;
    private FrameworkElement? _hoverPreviewAnchor;
    private bool _tabPreviewHooksWired;

    private void WireTabHoverPreviews()
    {
        if (_tabPreviewHooksWired) return;
        _tabPreviewHooksWired = true;
        foreach (var list in new[] { TabList, TopTabList, IconTabList })
        {
            if (list == null) continue;
            list.AddHandler(ToolTipService.ToolTipOpeningEvent, new ToolTipEventHandler((s, e) =>
            {
                if (_settings.TabHoverPreviews) e.Handled = true;
            }), true);
            list.PreviewMouseMove += TabStrip_PreviewMouseMove;
            list.MouseLeave += (_, _) => HideHoverPreviewSoon();
            list.PreviewMouseDown += TabStrip_PreviewMouseDown;
        }
        Deactivated += (_, _) => HideHoverPreview();
    }

    private static BrowserTab? TabFromVisual(object? src, ItemsControl list)
    {
        if (src is not DependencyObject d) return null;
        try
        {
            DependencyObject? cur = d;
            while (cur != null && cur != list)
            {
                if (cur is ListBoxItem lbi) return lbi.DataContext as BrowserTab;
                cur = cur is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(cur) ?? LogicalTreeHelper.GetParent(cur)
                    : LogicalTreeHelper.GetParent(cur);
            }
        }
        catch { }
        return null;
    }

    private void TabStrip_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        if (!_settings.MiddleClickCloseTab) return;
        var list = (ItemsControl)sender;
        var tab = TabFromVisual(e.OriginalSource, list);
        if (tab == null) return;
        e.Handled = true;
        HideHoverPreview();
        _ = CloseTabAsync(tab);
    }

    private void TabStrip_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_settings.TabHoverPreviews) return;
        var list = (ItemsControl)sender;
        var tab = TabFromVisual(e.OriginalSource, list);
        if (tab == null) { HideHoverPreviewSoon(); return; }
        if (ReferenceEquals(tab, _hoverPreviewTab) && _hoverPreviewWin != null) { PositionHoverPreview(); return; }

        _hoverPreviewTab = tab;
        _hoverPreviewAnchor = FindItemContainer(list, tab) ?? list;
        _hoverPreviewTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
        _hoverPreviewTimer.Stop();
        _hoverPreviewTimer.Tick -= HoverPreviewTimer_Tick;
        _hoverPreviewTimer.Tick += HoverPreviewTimer_Tick;
        _hoverPreviewTimer.Start();
    }

    private static FrameworkElement? FindItemContainer(ItemsControl list, BrowserTab tab)
    {
        try
        {
            if (list.ItemContainerGenerator.ContainerFromItem(tab) is FrameworkElement fe) return fe;
            foreach (var item in list.Items)
                if (item is BrowserTab bt && ReferenceEquals(bt, tab) && list.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement fe2)
                    return fe2;
        }
        catch { }
        return null;
    }

    private void HoverPreviewTimer_Tick(object? sender, EventArgs e)
    {
        _hoverPreviewTimer?.Stop();
        if (_hoverPreviewTab == null || !_settings.TabHoverPreviews || !IsLoaded) return;
        ShowHoverPreviewFor(_hoverPreviewTab, _hoverPreviewAnchor);
    }

    private void HideHoverPreviewSoon()
    {
        _hoverPreviewTimer?.Stop();
        _hoverPreviewTab = null;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_hoverPreviewTab == null) HideHoverPreview();
        }), DispatcherPriority.Input);
    }

    private void HideHoverPreview()
    {
        try { if (_hoverPreviewWin != null) { _hoverPreviewWin.Close(); _hoverPreviewWin = null; } } catch { }
    }

    private void ShowHoverPreviewFor(BrowserTab tab, FrameworkElement? anchor)
    {
        HideHoverPreview();
        if (tab.Closed) return;
        var (bg, fg, card, subtle) = DialogColors();
        bool hasShot = _tabThumbs.TryGetValue(tab, out var shot) && shot != null;

        var root = new StackPanel { Width = 320 };
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        if (tab.Icon != null)
        {
            var icon = new Image { Source = tab.Icon, Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(icon, Dock.Left);
            header.Children.Add(icon);
        }
        var title = new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(tab.Title) ? (string.IsNullOrEmpty(tab.Url) ? "New tab" : tab.Url) : tab.Title,
            FontWeight = FontWeights.SemiBold,
            FontSize = 12.5,
            Foreground = fg,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        header.Children.Add(title);
        root.Children.Add(header);

        if (hasShot && shot != null)
        {
            var frame = new Border
            {
                Height = 180,
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Black,
                ClipToBounds = true,
                Child = new Image { Source = shot, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            root.Children.Add(frame);
        }

        string sub = string.IsNullOrWhiteSpace(tab.Url) || tab.Url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)
            ? "Lemnis start page"
            : tab.Url;
        if (sub.Length > 110) sub = sub.Substring(0, 107) + "…";
        root.Children.Add(new TextBlock
        {
            Text = sub,
            FontSize = 11,
            Foreground = subtle,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, hasShot ? 6 : 0, 0, 0),
        });
        string state = (tab.Discarded ? "Unloaded to save memory · " : tab.Suspended ? "Sleeping · " : "") + (tab.IsMuted ? "Muted · " : "");
        root.Children.Add(new TextBlock
        {
            Text = state + (string.IsNullOrEmpty(tab.Url) ? "Blank tab" : "Click to switch"),
            FontSize = 10,
            Foreground = subtle,
            Opacity = 0.85,
            Margin = new Thickness(0, 5, 0, 0),
        });

        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            ShowActivated = false,
            IsHitTestVisible = false,
            Focusable = false,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            SizeToContent = SizeToContent.WidthAndHeight,
            Content = new Border
            {
                Background = card,
                BorderBrush = subtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10),
                Child = root,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, ShadowDepth = 3, Opacity = 0.28 },
            },
        };
        _hoverPreviewWin = win;
        PositionHoverPreview(win, anchor);
        win.Show();
        PositionHoverPreview(win, anchor);
    }

    private void PositionHoverPreview() => PositionHoverPreview(_hoverPreviewWin, _hoverPreviewAnchor);

    private static void PositionHoverPreview(Window? win, FrameworkElement? anchor)
    {
        if (win == null || anchor == null) return;
        try
        {
            var src = PresentationSource.FromVisual(anchor);
            if (src?.CompositionTarget == null) return;
            var toScreen = src.CompositionTarget.TransformToDevice;
            var fromScreen = src.CompositionTarget.TransformFromDevice;
            Point topLeft = fromScreen.Transform(anchor.PointToScreen(new Point(0, 0)));
            Point bottomRight = fromScreen.Transform(anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight)));
            double w = win.ActualWidth > 10 ? win.ActualWidth : 340;
            double h = win.ActualHeight > 10 ? win.ActualHeight : 240;

            double left = bottomRight.X + 8;
            double top = topLeft.Y;
            if (bottomRight.Y - topLeft.Y > 60 && anchor.ActualHeight < 50)
            {
                // top horizontal tab strip: below the tab, aligned to its left
                left = topLeft.X;
                top = bottomRight.Y + 6;
            }
            Rect area = SystemParameters.WorkArea;
            if (left + w > area.Right) left = Math.Max(area.Left, topLeft.X - w - 8);
            if (left + w > area.Right) left = Math.Max(area.Left, area.Right - w - 8);
            top = Math.Max(area.Top, Math.Min(top, area.Bottom - h - 8));
            win.Left = left;
            win.Top = top;
        }
        catch { }
    }

    private void CaptureTabThumbnailOnNav(BrowserTab tab)
    {
        if (!_settings.TabHoverPreviews || tab.IsPrivate || tab != _active) return;
        _ = CaptureTabThumbnailSafeAsync(tab, 1200);
    }

    private async Task CaptureTabThumbnailSafeAsync(BrowserTab tab, int timeoutMs)
    {
        if (!_settings.TabHoverPreviews || tab.IsPrivate || tab.Closed || tab.Discarded) return;
        if (tab.View?.CoreWebView2 is not { } core || tab.View.Visibility != Visibility.Visible) return;
        if (string.IsNullOrWhiteSpace(tab.Url) || tab.Url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
        try
        {
            async Task<byte[]?> GrabAsync()
            {
                using var ms = new MemoryStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
                return ms.ToArray();
            }
            var task = GrabAsync();
            var winner = await Task.WhenAny(task, Task.Delay(timeoutMs));
            if (winner != task) return;
            byte[]? bytes = await task;
            if (bytes == null || bytes.Length == 0 || tab.Closed) return;
            var bmp = new BitmapImage();
            using (var ms = new MemoryStream(bytes))
            {
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 640;
                bmp.StreamSource = ms;
                bmp.EndInit();
            }
            bmp.Freeze();
            _tabThumbs[tab] = bmp;
            // Prune stale thumbnails for closed tabs so memory stays bounded.
            if (_tabThumbs.Count > 60)
            {
                var live = new HashSet<BrowserTab>(AllWindows.SelectMany(w => w.AllTabsForEngine()));
                foreach (var k in _tabThumbs.Keys.Where(k => k.Closed || !live.Contains(k)).ToList()) _tabThumbs.Remove(k);
            }
        }
        catch { }
    }

    private void AddTabPreviewSettingsRows()
    {
        AddRow("Tabs", "hoverpreview", "Tabs", "\uE8A1", "\uE890",
            "Tab hover previews", "Show a page thumbnail and title when you hover over a tab. Screenshots stay in memory only and are never taken for Private tabs.",
            SettingCheck(() => _settings.TabHoverPreviews, v => { _settings.TabHoverPreviews = v; if (!v) HideHoverPreview(); }),
            extraWords: "hover preview thumbnail screenshot tooltip card tab peek");
    }

    private void AddTrackingAndTabPreviewRows()
    {
        AddRow("Privacy", "tracking", "Blocking", "\uEA18", "\uEA18",
            "Cross-site tracking prevention", "Engine-level protection from known trackers. Independent of ad blocking — Off does not turn off ad blocking.",
            SettingCombo(new[] { "Off", "Basic", "Balanced", "Strict" },
                () => _settings.TrackingPreventionLevel,
                v =>
                {
                    _settings.TrackingPreventionLevel = v;
                    _settings.PreventCrossSiteTracking = v != "Off";
                    ApplyTrackingPreventionToAllCores();
                }),
            extraWords: "tracking prevention strict balanced basic off privacy cross site");
        AddRow("Privacy", "adblock", "Blocking", "\uE8A8", "\uEA18",
            "Block ads (ad filter)", "Blocks ad domains and hides ad elements before pages load (Ctrl+Shift+L). Independent of tracking prevention.",
            SettingCheck(() => _settings.AdsEnabled, v => { _settings.AdsEnabled = v; ApplyAdFilterToAllTabs(); ApplyAdStylesToAllTabs(); UpdateToolbarState(); }),
            extraWords: "ads adblock ad blocker ublock filter shield block ads");
    }
}

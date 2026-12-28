using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Lemnis;

// Dynamic island. Two pages:
//   1. the media player (what is playing in any tab, always the first page when something plays),
//   2. downloads (live progress, and the last finished files with an Open button).
// Closed: a small black notch hangs from the top edge, centred. It shows the name of the playing media, or the download that is running.
// A thin progress line runs along its bottom edge while anything downloads. Hover it and it grows into the full card.
// Swipe RIGHT (drag right with the mouse, or a sideways two-finger swipe on the trackpad) for downloads, LEFT to return to the player.
//
// The notch lives in the top strip (outside the page, so the page engine cannot cover it). The expanded card is a Popup, which is its own
// window and can open over the page. It is the old sidebar media card moved into the popup, so play / pause / skip / mute / float keep the
// code they always had.
public partial class MainWindow
{
    private Border? _islandPill;
    private TextBlock? _islandTitle;
    private TextBlock? _islandGlyph;
    private Image? _islandIcon;
    private Grid? _islandStrip;
    private ColumnDefinition? _stripDone, _stripRest;
    private Popup? _islandPopup;
    private DispatcherTimer? _islandCloseTimer;
    private UIElement? _islandMediaPage;
    private StackPanel? _islandDlPage;
    private StackPanel? _islandDots;
    private int _islandPage;                 // 0 = player, 1 = downloads
    private bool _islandHasMedia;
    private double _islandDragStartX;
    private bool _islandDragging;
    private int _islandHWheel;
    private DateTime _islandSwipeAt = DateTime.MinValue;
    private HwndSourceHook? _islandHook;
    private DispatcherTimer? _dlTimer;
    private DownloadEntry? _dlLastDone;
    private DateTime _dlDoneUntil = DateTime.MinValue;
    private const double IslandCardWidth = 340;

    private static readonly Regex MediaTitleNoise = new(
        @"^\(\d+\)\s*|\s*[-|–•]\s*(YouTube Music|YouTube|Spotify|SoundCloud|Bandcamp)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static string CleanMediaTitle(string? title)
    {
        string t = (title ?? "").Trim();
        string c = MediaTitleNoise.Replace(t, "").Trim();
        return c.Length > 0 ? c : (t.Length > 0 ? t : "Playing media");
    }

    private static string IslandBytes(long b)
    {
        if (b < 1024) return b + " B";
        if (b < 1024 * 1024) return (b / 1024.0).ToString("0") + " KB";
        if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString("0.#") + " MB";
        return (b / 1073741824.0).ToString("0.##") + " GB";
    }

    private void BuildDynamicIsland()
    {
        // ---- the closed notch, in the top strip
        _islandGlyph = new TextBlock { Text = "♫", FontSize = 11, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) };
        _islandIcon = new Image { Width = 13, Height = 13, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(_islandIcon, BitmapScalingMode.HighQuality);
        _islandTitle = new TextBlock
        {
            FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, MaxWidth = 230,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(_islandGlyph);
        row.Children.Add(_islandIcon);
        row.Children.Add(_islandTitle);

        _stripDone = new ColumnDefinition { Width = new GridLength(0.001, GridUnitType.Star) };
        _stripRest = new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) };
        _islandStrip = new Grid { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 12, 0), Visibility = Visibility.Collapsed };
        _islandStrip.ColumnDefinitions.Add(_stripDone);
        _islandStrip.ColumnDefinitions.Add(_stripRest);
        var stripFill = new Border { CornerRadius = new CornerRadius(1) };
        stripFill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
        _islandStrip.Children.Add(stripFill);

        var content = new Grid();
        content.Children.Add(row);
        content.Children.Add(_islandStrip);

        _islandPill = new Border
        {
            Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 14, 14), Height = 26, MinWidth = 140, MaxWidth = 300,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed, Cursor = Cursors.Hand, Child = content, RenderTransform = new TranslateTransform(),
        };
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_islandPill, true);   // the strip is the window's drag area; the notch still gets the mouse
        Grid.SetRow(_islandPill, 0);
        Panel.SetZIndex(_islandPill, 50);
        Root.Children.Add(_islandPill);

        // ---- the expanded card: the old sidebar media card, restyled, with a second page for downloads
        (MediaControllerCard.Parent as Panel)?.Children.Remove(MediaControllerCard);
        MediaControllerCard.Visibility = Visibility.Visible;
        MediaControllerCard.Margin = new Thickness(0);
        MediaControllerCard.Padding = new Thickness(14, 10, 14, 12);
        MediaControllerCard.Width = IslandCardWidth;
        MediaControllerCard.Background = Brushes.Black;
        MediaControllerCard.BorderBrush = new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF));
        MediaControllerCard.CornerRadius = new CornerRadius(0, 0, 22, 22);
        MediaControllerCard.RenderTransformOrigin = new Point(0.5, 0);
        MediaControllerCard.RenderTransform = new ScaleTransform(1, 1);
        MediaVizHost.Visibility = Visibility.Collapsed;   // the little equalizer is gone
        MediaControllerCard.Resources["TextBrush"] = Brushes.White;
        MediaControllerCard.Resources["SubtleBrush"] = new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xBC));
        MediaControllerCard.Resources["ControlBrush"] = new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));

        _islandMediaPage = MediaControllerCard.Child;
        MediaControllerCard.Child = null;
        if (_islandMediaPage != null) _islandMediaPage.RenderTransform = new TranslateTransform();
        _islandDlPage = new StackPanel { Visibility = Visibility.Collapsed, RenderTransform = new TranslateTransform() };
        var pages = new Grid { MinHeight = 84 };
        if (_islandMediaPage != null) pages.Children.Add(_islandMediaPage);
        pages.Children.Add(_islandDlPage);
        _islandDots = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        var outer = new StackPanel();
        outer.Children.Add(pages);
        outer.Children.Add(_islandDots);
        MediaControllerCard.Child = outer;

        _islandPopup = new Popup
        {
            AllowsTransparency = true, StaysOpen = true, Focusable = false, PopupAnimation = PopupAnimation.None,
            Placement = PlacementMode.Relative, PlacementTarget = _islandPill, Child = MediaControllerCard,
        };

        _islandCloseTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _islandCloseTimer.Tick += (_, _) =>
        {
            // stays open while the pointer is on the notch or on the card; closes shortly after it leaves
            if (PointerInside(MediaControllerCard) || (_islandPill != null && PointerInside(_islandPill))) return;
            CloseIsland();
        };
        _islandPill.MouseEnter += (_, _) => OpenIsland();
        _islandPill.MouseLeftButtonUp += async (_, _) =>
        {
            if (_islandHasMedia) await JumpToMediaTabAsync();
            else OpenDownloadsWindow();
        };

        // swipe with the mouse: press on the card (not on a button) and drag sideways
        MediaControllerCard.PreviewMouseLeftButtonDown += (_, e) =>
        {
            _islandDragging = !IsInsideButton(e.OriginalSource as DependencyObject);
            _islandDragStartX = e.GetPosition(MediaControllerCard).X;
        };
        MediaControllerCard.PreviewMouseMove += (_, e) =>
        {
            if (!_islandDragging) return;
            if (e.LeftButton != MouseButtonState.Pressed) { _islandDragging = false; return; }
            double dx = e.GetPosition(MediaControllerCard).X - _islandDragStartX;
            if (Math.Abs(dx) < 48) return;
            _islandDragging = false;
            IslandSwipe(dx > 0 ? 1 : -1);
        };
        MediaControllerCard.PreviewMouseLeftButtonUp += (_, _) => _islandDragging = false;
        _islandHook = IslandHwndHook;

        Deactivated += (_, _) => CloseIsland();
        SizeChanged += (_, _) => CloseIsland();
        LocationChanged += (_, _) => CloseIsland();
        Closed += (_, _) => { CloseIsland(); _dlTimer?.Stop(); if (_islandPopup != null) _islandPopup.Child = null; };
    }

    private static bool IsInsideButton(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is Button) return true;
            d = (d is Visual || d is System.Windows.Media.Media3D.Visual3D) ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private static bool PointerInside(FrameworkElement el)
    {
        try
        {
            if (!el.IsVisible) return false;
            Point p = Mouse.GetPosition(el);
            return p.X >= 0 && p.Y >= 0 && p.X <= el.ActualWidth && p.Y <= el.ActualHeight;
        }
        catch { return false; }
    }

    /// <summary>A sideways two-finger swipe arrives as WM_MOUSEHWHEEL, which WPF ignores; the popup's window is hooked while it is open.</summary>
    private IntPtr IslandHwndHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x020E)
        {
            int delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            _islandHWheel += delta;
            if (Math.Abs(_islandHWheel) >= 120 && DateTime.UtcNow >= _islandSwipeAt)
            {
                int dir = _islandHWheel > 0 ? 1 : -1;
                _islandHWheel = 0;
                _islandSwipeAt = DateTime.UtcNow.AddMilliseconds(450);
                Dispatcher.BeginInvoke(new Action(() => IslandSwipe(dir)));
            }
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void OpenIsland()
    {
        if (_islandPopup == null || _islandPill == null || _islandPopup.IsOpen || _islandPill.Visibility != Visibility.Visible) return;
        _islandPage = _islandHasMedia ? 0 : 1;   // the player is always the first thing you see when something is playing
        ApplyIslandPage(false);
        RefreshDownloadsPage();
        _islandPopup.HorizontalOffset = (_islandPill.ActualWidth - IslandCardWidth) / 2;
        _islandPopup.VerticalOffset = 0;
        _islandPopup.IsOpen = true;
        if (MediaControllerCard.RenderTransform is ScaleTransform st)
        {
            var ease = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };
            st.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = ease });
            st.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = ease });
        }
        MediaControllerCard.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(150)));
        _islandCloseTimer?.Start();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try { if (HwndSource.FromVisual(MediaControllerCard) is HwndSource src && _islandHook != null) src.AddHook(_islandHook); } catch { }
        }), DispatcherPriority.Loaded);
    }

    private void CloseIsland()
    {
        _islandCloseTimer?.Stop();
        if (_islandPopup != null && _islandPopup.IsOpen) _islandPopup.IsOpen = false;
    }

    private void SetIslandVisible(bool on)
    {
        if (_islandPill == null) return;
        if (on)
        {
            if (_islandPill.Visibility != Visibility.Visible)
            {
                _islandPill.Visibility = Visibility.Visible;
                if (_ready) AnimatePopIn(_islandPill, slideY: -8, slideX: 0, ms: 200);
            }
        }
        else
        {
            CloseIsland();
            _islandPill.Visibility = Visibility.Collapsed;
        }
    }

    // ---------------------------------------------------------------- what the island shows

    private bool IslandDownloadsAvailable() => _liveDownloads.Count > 0 || DateTime.UtcNow < _dlDoneUntil;

    /// <summary>Called for media changes (UpdateMediaControllerUi) and download changes: decides if the notch is there, what it says, which pages exist.</summary>
    private void RefreshIsland()
    {
        if (_islandPill == null) return;
        bool dl = IslandDownloadsAvailable();
        if (!_islandHasMedia && !dl) { SetIslandVisible(false); return; }
        SetIslandVisible(true);
        if (!_islandHasMedia) UpdateIslandPillForDownload();
        UpdateIslandStrip();
        if (_islandPage == 1 && !dl) _islandPage = 0;
        if (_islandPage == 0 && !_islandHasMedia && dl) _islandPage = 1;
        ApplyIslandPage(false);
        RefreshDownloadsPage();
    }

    private void UpdateIslandPill(BrowserTab tab)
    {
        if (_islandTitle == null || _islandIcon == null || _islandGlyph == null) return;
        string title = CleanMediaTitle(tab.Title);
        _islandTitle.Text = title;
        MediaTitleText.Text = title;   // the expanded card shows the same cleaned-up name
        if (tab.Icon != null)
        {
            _islandIcon.Source = tab.Icon;
            _islandIcon.Visibility = Visibility.Visible;
            _islandGlyph.Visibility = Visibility.Collapsed;
        }
        else
        {
            _islandIcon.Source = null;
            _islandIcon.Visibility = Visibility.Collapsed;
            _islandGlyph.Text = "♫";
            _islandGlyph.Visibility = Visibility.Visible;
        }
    }

    private void UpdateIslandPillForDownload()
    {
        if (_islandTitle == null || _islandIcon == null || _islandGlyph == null) return;
        _islandIcon.Visibility = Visibility.Collapsed;
        _islandGlyph.Visibility = Visibility.Visible;
        var act = _liveDownloads.Keys.FirstOrDefault(d => d.Status == "Downloading") ?? _liveDownloads.Keys.FirstOrDefault();
        if (act != null)
        {
            _islandGlyph.Text = "↓";
            int pct = act.TotalBytes > 0 ? (int)Math.Round(100.0 * act.ReceivedBytes / act.TotalBytes) : -1;
            _islandTitle.Text = pct >= 0 ? $"{act.FileName} · {pct}%" : act.FileName;
        }
        else if (_dlLastDone != null)
        {
            _islandGlyph.Text = "✓";
            _islandTitle.Text = "Downloaded " + _dlLastDone.FileName;
        }
    }

    private void UpdateIslandStrip()
    {
        if (_islandStrip == null || _stripDone == null || _stripRest == null) return;
        var act = _liveDownloads.Keys.FirstOrDefault(d => d.Status == "Downloading") ?? _liveDownloads.Keys.FirstOrDefault();
        if (act == null) { _islandStrip.Visibility = Visibility.Collapsed; return; }
        double f = act.TotalBytes > 0 ? Math.Min(1.0, (double)act.ReceivedBytes / act.TotalBytes) : 0;
        _stripDone.Width = new GridLength(Math.Max(0.001, f), GridUnitType.Star);
        _stripRest.Width = new GridLength(Math.Max(0.001, 1 - f), GridUnitType.Star);
        _islandStrip.Visibility = Visibility.Visible;
    }

    // ---------------------------------------------------------------- pages and swiping

    private void IslandSwipe(int dir)
    {
        int target = _islandPage;
        if (dir > 0 && IslandDownloadsAvailable()) target = 1;       // swipe right: downloads
        else if (dir < 0 && _islandHasMedia) target = 0;             // swipe left: back to the player
        if (target == _islandPage) return;
        _islandPage = target;
        ApplyIslandPage(true);
        RefreshDownloadsPage();
    }

    private void ApplyIslandPage(bool animate)
    {
        if (_islandMediaPage == null || _islandDlPage == null) return;
        bool wantDl = _islandPage == 1;
        UIElement show = wantDl ? _islandDlPage : _islandMediaPage;
        UIElement hide = wantDl ? _islandMediaPage : _islandDlPage;
        bool changed = show.Visibility != Visibility.Visible;
        hide.Visibility = Visibility.Collapsed;
        show.Visibility = Visibility.Visible;
        if (animate && changed && show.RenderTransform is TranslateTransform tt)
        {
            var dur = TimeSpan.FromMilliseconds(200);
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(wantDl ? 36 : -36, 0, dur) { EasingFunction = ease });
            show.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, dur));
        }
        RefreshIslandDots();
    }

    private void RefreshIslandDots()
    {
        if (_islandDots == null) return;
        _islandDots.Children.Clear();
        bool both = _islandHasMedia && IslandDownloadsAvailable();
        _islandDots.Visibility = both ? Visibility.Visible : Visibility.Collapsed;
        if (!both) return;
        for (int i = 0; i < 2; i++)
        {
            int page = i;
            var dot = new Ellipse
            {
                Width = 6, Height = 6, Margin = new Thickness(4, 2, 4, 2), Fill = Brushes.White,
                Opacity = i == _islandPage ? 1 : 0.35, Cursor = Cursors.Hand,
            };
            dot.MouseLeftButtonUp += (_, _) => IslandSwipe(page == 1 ? 1 : -1);
            _islandDots.Children.Add(dot);
        }
    }

    // ---------------------------------------------------------------- downloads page

    private void StartIslandDownloadWatch()
    {
        _dlTimer ??= CreateDlTimer();
        if (!_dlTimer.IsEnabled) _dlTimer.Start();
        RefreshIsland();
    }

    private DispatcherTimer CreateDlTimer()
    {
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        t.Tick += (_, _) =>
        {
            RefreshIsland();
            if (_liveDownloads.Count == 0 && DateTime.UtcNow >= _dlDoneUntil) t.Stop();
        };
        return t;
    }

    private void RefreshDownloadsPage()
    {
        if (_islandDlPage == null) return;
        if (_islandPage != 1 && !(_islandPopup?.IsOpen ?? false)) return;   // only build what can be looked at
        _islandDlPage.Children.Clear();
        _islandDlPage.Children.Add(new TextBlock
        {
            Text = "Downloads", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, Margin = new Thickness(2, 0, 0, 8),
        });
        var rows = _settings.Downloads.AsEnumerable().Reverse().Take(3).ToList();
        if (rows.Count == 0)
        {
            var none = new TextBlock { Text = "Nothing downloaded yet", FontSize = 11.5 };
            none.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
            _islandDlPage.Children.Add(none);
            return;
        }
        foreach (var d in rows) _islandDlPage.Children.Add(BuildIslandDownloadRow(d));
    }

    private UIElement BuildIslandDownloadRow(DownloadEntry d)
    {
        bool live = _liveDownloads.TryGetValue(d, out var op);
        bool done = d.Status == "Completed";
        double frac = d.TotalBytes > 0 ? Math.Min(1.0, (double)d.ReceivedBytes / d.TotalBytes) : (done ? 1.0 : 0.0);

        var grid = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock
        {
            Text = d.FileName, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        if (live)
        {
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 5, 0, 3) };
            bar.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF)) });
            var fillGrid = new Grid();
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, frac), GridUnitType.Star) });
            fillGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.001, 1 - frac), GridUnitType.Star) });
            var fill = new Border { CornerRadius = new CornerRadius(2) };
            fill.SetResourceReference(Border.BackgroundProperty, "AccentBrush");
            fillGrid.Children.Add(fill);
            bar.Children.Add(fillGrid);
            left.Children.Add(bar);
        }
        string status = live
            ? (d.TotalBytes > 0 ? $"{(int)Math.Round(frac * 100)}% · {IslandBytes(d.ReceivedBytes)} of {IslandBytes(d.TotalBytes)}" : IslandBytes(d.ReceivedBytes))
            : (done ? "Completed" : d.Status);
        var st = new TextBlock { Text = status, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis };
        st.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        left.Children.Add(st);
        grid.Children.Add(left);

        Button? btn = null;
        if (live && op != null)
        {
            var opLocal = op;
            btn = new Button { Content = "✕", Width = 24, ToolTip = "Cancel download" };
            btn.Click += (_, _) =>
            {
                try { opLocal.Cancel(); } catch { }
                _liveDownloads.Remove(d);
                d.Status = "Canceled";
                QueueSave();
                RefreshIsland();
            };
        }
        else if (done)
        {
            btn = new Button { Content = "Open", Padding = new Thickness(8, 2, 8, 2), ToolTip = "Open the file" };
            btn.Click += (_, _) => OpenDownloadedFile(d);
        }
        if (btn != null)
        {
            if (TryFindResource("GhostButton") is Style ghost) btn.Style = ghost;
            btn.FontSize = 11.5;
            btn.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(btn, 1);
            grid.Children.Add(btn);
        }
        return grid;
    }
}

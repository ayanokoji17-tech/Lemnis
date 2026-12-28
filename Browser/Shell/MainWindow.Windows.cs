using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

// Multiple windows (0.14.47, tabs + history + pop-up blocker in 0.14.74). Ctrl+N (and >newwindow, page menu "New window")
// opens an extra browser window that starts on a small custom start page (a search box, never a search site). Dragging a
// tab out of the main window and letting go outside it moves that page into its own window (private tabs stay put).
// An extra window is lighter than the main one: a thin tab strip (click to select, x to close, + for a new tab), back /
// forward / reload / address bar, "Move to main window" (⤒) to turn the current tab into a main-window tab. Links that
// open a new tab or window land as a tab in the SAME extra window; clicks only (script pop-ups follow the main window's
// "Block pop-ups" switch and "Always allow" list). Visited pages are recorded in the shared history (extra windows are
// never private). Keys inside the extra window (not inside the page): Ctrl+T new tab, Ctrl+W close tab, Ctrl+Tab /
// Ctrl+Shift+Tab switch tabs, Ctrl+L address, Ctrl+N new window. It shares the Default Space's engine (cookies, logins), the
// ad filter, HTTPS-only and per-site user agents. NOT in extra windows: shortcuts inside the page, extensions toolbar,
// sidebar, Spaces, split view. Extra windows close with the main window and are never restored at startup.
public partial class MainWindow
{
    private readonly List<Window> _extraWindows = new();
    private bool _extraWindowsWired;
    private bool _extraShutdown;                                   // main window closing: do not remember those windows
    private readonly List<List<string>> _closedWindows = new();    // tabs of recently closed extra windows (0.14.77)

    private void NoteClosedWindow(List<string> urls)
    {
        if (_extraShutdown || urls.Count == 0) return;
        _closedWindows.Add(urls);
        if (_closedWindows.Count > 5) _closedWindows.RemoveAt(0);
    }

    /// <summary>Reopens the last closed extra window with all its tabs (>reopenwindow, page menu).</summary>
    private void ReopenClosedWindow()
    {
        if (_closedWindows.Count == 0) { ShowToast("No closed window to reopen"); return; }
        var urls = _closedWindows[^1];
        _closedWindows.RemoveAt(_closedWindows.Count - 1);
        OpenNewWindow(urls[0], urls.Skip(1).ToList());
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINTW { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINTW p);

    private bool CursorOutsideWindow()
    {
        try
        {
            if (!GetCursorPos(out var p)) return false;
            Point a = PointToScreen(new Point(0, 0)), b = PointToScreen(new Point(ActualWidth, ActualHeight));
            return p.X < a.X || p.Y < a.Y || p.X > b.X || p.Y > b.Y;
        }
        catch { return false; }
    }

    /// <summary>Ctrl+N, "New window", a dragged-out tab: opens a full copy of the launch window (sidebar, Spaces, new tab page) with one tab.</summary>
    private void OpenNewWindow(string? url = null, List<string>? moreUrls = null, Point? atScreenDip = null)
    {
        try
        {
            var win = new MainWindow(this, url, _current?.Name, atScreenDip);
            if (moreUrls != null) foreach (var u in moreUrls) win._pendingExternal.Add(u);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            ShowToast("Could not open a new window: " + ex.Message);
        }
    }

    private Point? CursorDip()
    {
        try
        {
            if (!GetCursorPos(out var p)) return null;
            var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
            return m is System.Windows.Media.Matrix mx ? new Point(p.X * mx.M11, p.Y * mx.M22) : new Point(p.X, p.Y);
        }
        catch { return null; }
    }

    private async Task PopOutTabAsync(BrowserTab tab)
    {
        if (tab.IsPrivate) { ShowToast("Private tabs cannot move to another window"); return; }
        string url = tab.Url ?? "";
        var at = CursorDip();
        if (UrlUtil.HostOf(url).Length == 0) { OpenNewWindow(null, null, at); return; }
        OpenNewWindow(url, null, at);
        try { await CloseTabAsync(tab); } catch { }
    }

    /// <summary>Called after a tab is dragged from this window and dropped into another window's tab bar.</summary>
    internal async Task RemoveTabAfterMoveOutAsync(BrowserTab tab)
    {
        int totalTabs = _spaces.Sum(s => s.Tabs.Count);
        if (totalTabs <= 1 && AllWindows.Count > 1)
        {
            Close();
            return;
        }
        try { await CloseTabAsync(tab); } catch { }
    }

    private sealed class ExtraTab
    {
        public WebView2 View = new() { Visibility = Visibility.Hidden };
        public Border Header = new();
        public TextBlock Label = new();
        public string Title = "New tab";
        public bool IsStart = true;
        public Task? Init;
    }

    private sealed class ExtraBrowserWindow : Window
    {
        private readonly MainWindow _main;
        private readonly TextBox _address = new() { FontSize = 13, Padding = new Thickness(8, 4, 8, 4), VerticalContentAlignment = VerticalAlignment.Center };
        private readonly Grid _start = new();
        private readonly Grid _body = new();
        private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 0) };
        private readonly Button _plus;
        private TextBox _startBox;
        private readonly List<ExtraTab> _tabs = new();
        private ExtraTab? _cur;
        private readonly string? _firstUrl;
        public List<string>? MoreUrls;
        private readonly System.Windows.Media.Brush _bg, _fg, _card, _subtle;

        public ExtraBrowserWindow(MainWindow main, string? url)
        {
            _main = main;
            _firstUrl = url;
            Title = "Lemnis";
            Icon = main.Icon;
            Width = Math.Min(1280, SystemParameters.WorkArea.Width - 80);
            Height = Math.Min(860, SystemParameters.WorkArea.Height - 80);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var (bg, fg, card, subtle) = main.DialogColors();
            _bg = bg; _fg = fg; _card = card; _subtle = subtle;
            Background = bg;
            Foreground = fg;

            Button Btn(string glyph, string tip)
            {
                var b = new Button { Content = glyph, ToolTip = tip, Width = 32, Height = 28, Margin = new Thickness(2, 0, 2, 0),
                    FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12 };
                if (main.TryFindResource("GhostButton") is Style st) b.Style = st;
                return b;
            }
            var back = Btn("\uE72B", "Back");
            var fwd = Btn("\uE72A", "Forward");
            var reload = Btn("\uE72C", "Reload");
            var toMain = Btn("\uE8A7", "Move this tab to the main window");
            _plus = Btn("\uE710", "New tab (Ctrl+T)");
            _address.Background = card;
            _address.Foreground = fg;
            _address.CaretBrush = fg;
            _address.BorderThickness = new Thickness(0);
            var bar = new DockPanel { Margin = new Thickness(8, 6, 8, 6) };
            foreach (var b in new[] { back, fwd, reload }) { DockPanel.SetDock(b, Dock.Left); bar.Children.Add(b); }
            DockPanel.SetDock(toMain, Dock.Right);
            bar.Children.Add(toMain);
            bar.Children.Add(_address);
            _strip.Children.Add(_plus);
            var stripScroll = new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _strip };

            // start page: the same look as the main window's new tab (theme gradient, wallpaper, infinity sign + name, search card)
            var (pageBrush, markBrush) = main.NewTabLook();
            _start.Background = pageBrush;
            var wallpaper = new Border { IsHitTestVisible = false };
            wallpaper.SetResourceReference(Border.BackgroundProperty, "NewTabWallpaperBrush");
            _start.Children.Add(wallpaper);
            var edge = main.TryFindResource("BorderSubtleBrush") as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Transparent;
            var markPath = new System.Windows.Shapes.Path
            {
                Data = System.Windows.Media.Geometry.Parse("M32,30 C22,13 3,10 3,29 C3,48 22,48 32,30 C42,12 61,10 61,29 C61,48 42,48 32,30 Z M20,1 L20,39 C20,46 25,50 33,50 L46,50"),
                Width = 46, Height = 40, Stretch = System.Windows.Media.Stretch.Uniform, StrokeThickness = 3.5,
                StrokeLineJoin = System.Windows.Media.PenLineJoin.Round, Stroke = markBrush,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            };
            var logoRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            logoRow.Children.Add(markPath);
            logoRow.Children.Add(new TextBlock { Text = "Lemnis", FontFamily = new System.Windows.Media.FontFamily("Georgia"), FontSize = 28,
                Foreground = fg, Opacity = 0.92, VerticalAlignment = VerticalAlignment.Center });
            var logoCard = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(14), Padding = new Thickness(18, 6, 18, 6),
                Margin = new Thickness(0, 0, 0, 18), Background = card, BorderBrush = edge, BorderThickness = new Thickness(1), Child = logoRow,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 18, ShadowDepth = 3, Opacity = 0.10, Color = System.Windows.Media.Colors.Black },
            };
            _startBox = new TextBox { FontSize = 15.5, Padding = new Thickness(4, 8, 4, 8), Background = System.Windows.Media.Brushes.Transparent,
                Foreground = fg, CaretBrush = fg, BorderThickness = new Thickness(0) };
            var placeholder = new TextBlock { Text = "Search or enter URL...", FontSize = 15.5, Foreground = subtle,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), IsHitTestVisible = false };
            _startBox.TextChanged += (_, _) => placeholder.Visibility = _startBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var boxHost = new Grid();
            boxHost.Children.Add(placeholder);
            boxHost.Children.Add(_startBox);
            var searchRow = new DockPanel { LastChildFill = true };
            var glass = new TextBlock { Text = "\u2315", FontSize = 17, Foreground = subtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
            DockPanel.SetDock(glass, Dock.Left);
            searchRow.Children.Add(glass);
            searchRow.Children.Add(boxHost);
            var searchCard = new Border
            {
                CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), Padding = new Thickness(10, 6, 10, 6),
                BorderBrush = edge, Background = card, Child = searchRow,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Opacity = 0.16, Color = System.Windows.Media.Colors.Black },
            };
            var startStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Width = 580, Margin = new Thickness(0, -24, 0, 0) };
            startStack.Children.Add(logoCard);
            startStack.Children.Add(searchCard);
            _start.Children.Add(startStack);

            _body.Children.Add(_start);
            var root = new DockPanel();
            DockPanel.SetDock(stripScroll, Dock.Top);
            DockPanel.SetDock(bar, Dock.Top);
            root.Children.Add(stripScroll);
            root.Children.Add(bar);
            root.Children.Add(_body);
            Content = root;

            back.Click += (_, _) => { try { if (_cur?.View.CoreWebView2?.CanGoBack == true) _cur.View.CoreWebView2.GoBack(); } catch { } };
            fwd.Click += (_, _) => { try { if (_cur?.View.CoreWebView2?.CanGoForward == true) _cur.View.CoreWebView2.GoForward(); } catch { } };
            reload.Click += (_, _) => { try { _cur?.View.CoreWebView2?.Reload(); } catch { } };
            _plus.Click += (_, _) => _ = NewTabAsync(null);
            toMain.Click += async (_, _) =>
            {
                var t = _cur;
                if (t is null) return;
                string u = t.View.CoreWebView2?.Source ?? "";
                if (UrlUtil.HostOf(u).Length > 0) await _main.AddTabAsync(u);
                _main.Activate();
                CloseTab(t);
            };
            _address.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _ = Go(_address.Text); e.Handled = true; } };
            _startBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { _ = Go(_startBox.Text); e.Handled = true; } };
            PreviewKeyDown += (_, e) =>
            {
                bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
                bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
                if (ctrl && e.Key == Key.L) { _address.Focus(); _address.SelectAll(); e.Handled = true; }
                else if (ctrl && e.Key == Key.N) { _main.OpenNewWindow(); e.Handled = true; }
                else if (ctrl && e.Key == Key.T) { _ = NewTabAsync(null); e.Handled = true; }
                else if (ctrl && e.Key == Key.W) { if (_cur != null) CloseTab(_cur); e.Handled = true; }
                else if (ctrl && e.Key == Key.Tab) { Cycle(shift ? -1 : 1); e.Handled = true; }
            };
            Loaded += async (_, _) =>
            {
                await NewTabAsync(_firstUrl);
                if (MoreUrls is { Count: > 0 })
                {
                    foreach (var u in MoreUrls) await NewTabAsync(u);
                    if (_tabs.Count > 0) Select(_tabs[0]);
                }
            };
            Closed += (_, _) => { _main.NoteClosedWindow(OpenUrls()); foreach (var t in _tabs.ToList()) { KillView(t.View); } };
        }

        private List<string> OpenUrls() => _tabs.Where(t => !t.IsStart)
            .Select(t => t.View.CoreWebView2?.Source ?? "").Where(u => UrlUtil.HostOf(u).Length > 0).ToList();

        private async Task NewTabAsync(string? url)
        {
            var t = new ExtraTab();
            t.Label = new TextBlock { Text = "New tab", FontSize = 12, MaxWidth = 150, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = _fg, VerticalAlignment = VerticalAlignment.Center };
            var close = new TextBlock { Text = "×", FontSize = 14, Margin = new Thickness(8, 0, 0, 0), Foreground = _subtle, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            var dock = new DockPanel();
            DockPanel.SetDock(close, Dock.Right);
            dock.Children.Add(close);
            dock.Children.Add(t.Label);
            t.Header = new Border { Child = dock, Padding = new Thickness(10, 4, 8, 4), Margin = new Thickness(0, 4, 2, 4), CornerRadius = new CornerRadius(6), Background = System.Windows.Media.Brushes.Transparent, Cursor = Cursors.Hand };
            t.Header.MouseLeftButtonUp += (_, e) => { if (!e.Handled) Select(t); };
            close.MouseLeftButtonUp += (_, e) => { e.Handled = true; CloseTab(t); };
            _tabs.Add(t);
            _strip.Children.Insert(_strip.Children.Count - 1, t.Header);   // before the + button
            _body.Children.Insert(0, t.View);
            Select(t);
            t.Init = InitTabAsync(t);
            await t.Init;
            if (!string.IsNullOrEmpty(url)) await Go(url, t);
            else if (_cur == t) _startBox.Focus();
        }

        private void Select(ExtraTab t)
        {
            _cur = t;
            foreach (var x in _tabs)
            {
                x.View.Visibility = x == t && !x.IsStart ? Visibility.Visible : Visibility.Hidden;   // airspace: only one page shows
                x.Header.Background = x == t ? _card : System.Windows.Media.Brushes.Transparent;
            }
            _start.Visibility = t.IsStart ? Visibility.Visible : Visibility.Collapsed;
            string src = t.View.CoreWebView2?.Source ?? "";
            _address.Text = t.IsStart ? "" : src;
            Title = (t.IsStart ? "New tab" : t.Title) + " · Lemnis";
            if (t.IsStart) { _startBox.Text = ""; _startBox.Focus(); }
            else { try { t.View.Focus(); } catch { } }
        }

        private void CloseTab(ExtraTab t)
        {
            int i = _tabs.IndexOf(t);
            if (i < 0) return;
            _tabs.RemoveAt(i);
            _strip.Children.Remove(t.Header);
            _body.Children.Remove(t.View);
            KillView(t.View);
            if (_tabs.Count == 0) { Close(); return; }
            if (_cur == t) Select(_tabs[Math.Min(i, _tabs.Count - 1)]);
        }

        private void Cycle(int dir)
        {
            if (_tabs.Count < 2 || _cur is null) return;
            int i = (_tabs.IndexOf(_cur) + dir + _tabs.Count) % _tabs.Count;
            Select(_tabs[i]);
        }

        private async Task InitTabAsync(ExtraTab t)
        {
            try
            {
                var env = await _main.GetEnvironmentForSpaceAsync(_main._spaces.FirstOrDefault()?.Name ?? "Default");
                t.View.DefaultBackgroundColor = _main.WebViewBackColor();
                await t.View.EnsureCoreWebView2Async(env);
                var core = t.View.CoreWebView2;
                _main.ApplyEngineSettings(core);
                _main.EnsureAdFilter(core);
                _main.WireBasicAuth(core);
                _main.WireHttpsOnly(core);
                _main.WireSiteBlocker(core);
                _main.WireErrorPage(core);
                _main.WireSiteRules(core);
                _main.WireSiteUserAgent(core);
                core.SourceChanged += (_, _) => { if (_cur == t && !t.IsStart && !_address.IsKeyboardFocused) _address.Text = core.Source; };
                core.DocumentTitleChanged += (_, _) =>
                {
                    t.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? core.Source : core.DocumentTitle;
                    t.Label.Text = t.Title;
                    if (_cur == t) Title = t.Title + " · Lemnis";
                };
                core.NavigationCompleted += (_, e) =>
                {
                    if (e.IsSuccess) _main.RecordHistoryCore(core.DocumentTitle, core.Source);   // shared history; extra windows are never private
                };
                core.NewWindowRequested += (_, e) =>
                {
                    if (_main.BlockPopupFor(core.Source, e)) return;   // MainWindow.PopupBlocker.cs
                    e.Handled = true;
                    if (!string.IsNullOrEmpty(e.Uri)) _ = NewTabAsync(e.Uri);   // links open as a tab in this window
                };
                core.WindowCloseRequested += (_, _) => CloseTab(t);
            }
            catch { _main.ShowToast("Could not open the page engine in the new window"); }
        }

        private async Task Go(string? text, ExtraTab? tab = null)
        {
            var t = tab ?? _cur;
            if (t is null) return;
            var s = _main._settings;
            string? url = UrlUtil.ResolveInput(text, s.DefaultSearchTemplate, s.SiteShortcuts, s.TryHttpsFirst);
            if (url is null) return;
            if (t.Init != null) { try { await t.Init; } catch { } }
            if (t.View.CoreWebView2 is null) return;
            t.IsStart = false;
            if (_cur == t) Select(t);
            try { t.View.CoreWebView2.Navigate(url); } catch { }
            if (_cur == t) _address.Text = url;
            t.View.Focus();
        }
    }
}

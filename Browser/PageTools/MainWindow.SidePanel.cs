using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Lemnis;

// Side panel (0.14.87, queue 5 item 62, last item of queue 5). Page menu "Side panel", >sidepanel / >panel, Alt+S.
// A column to the RIGHT of the page (not over it, so the WebView2 airspace rule is respected; the page simply gets narrower).
// Four tabs: Bookmarks, Reading list, History (with a filter box) and Notes (0.14.95: a free-text scratchpad saved as you type). Click opens in the current tab, Ctrl+click opens a new tab,
// Delete removes the highlighted entry (history / bookmarks / reading list). The column is added to the main body grid at run
// time (no XAML change): ViewportOuterFrame's parent grid gets a 4th column, 0 wide while closed. It always starts closed;
// only the last used tab is remembered (BrowserSettings.SidePanelTab). Lists are rebuilt when the panel opens, when the tab or
// the filter changes and after a removal (not live while other windows add history).
public partial class MainWindow
{
    private static readonly string[] SideTabs = { "Bookmarks", "Reading list", "History", "Notes" };

    private ColumnDefinition? _sideCol;
    private Border? _sideHost;
    private StackPanel? _sideList;
    private ScrollViewer? _sideScroll;
    private TextBox? _sideNotes;
    private TextBox? _sideFilter;
    private readonly List<Button> _sideTabButtons = new();
    private bool _sideOpen;

    private void ToggleSidePanel()
    {
        if (_sideOpen) CloseSidePanel(); else OpenSidePanel();
    }

    private void CloseSidePanel()
    {
        _sideOpen = false;
        if (_sideCol != null) _sideCol.Width = new GridLength(0);
        if (_sideHost != null) _sideHost.Visibility = Visibility.Collapsed;
    }

    private void OpenSidePanel()
    {
        if (!EnsureSidePanel()) { ShowToast("Side panel is not available"); return; }
        _sideOpen = true;
        _sideCol!.Width = new GridLength(320);
        _sideHost!.Visibility = Visibility.Visible;
        if (_sideFilter != null) _sideFilter.Text = "";
        RefreshSidePanel();
        if (_settings.SidePanelTab == "Notes" && _sideNotes != null) FocusLater(_sideNotes);
        else FocusLater(_sideFilter!);
    }

    private bool EnsureSidePanel()
    {
        if (_sideHost != null) return true;
        if (ViewportOuterFrame.Parent is not Grid body) return false;

        var (bg, fg, card, subtle) = DialogColors();
        _sideCol = new ColumnDefinition { Width = new GridLength(0) };
        body.ColumnDefinitions.Add(_sideCol);

        var root = new DockPanel { LastChildFill = true };

        // header: tabs + close
        var head = new DockPanel { Margin = new Thickness(8, 8, 8, 4), LastChildFill = true };
        var close = new Button { Content = "✕", Width = 24, Height = 24, Focusable = false, ToolTip = "Close side panel" };
        if (TryFindResource("GhostButton") is Style gs) close.Style = gs;
        close.Click += (_, _) => CloseSidePanel();
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var name in SideTabs)
        {
            string n = name;
            var b = new Button { Content = n, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0), Focusable = false, Cursor = Cursors.Hand };
            if (TryFindResource("GhostButton") is Style st) b.Style = st;
            b.Click += (_, _) => { _settings.SidePanelTab = n; QueueSave(); RefreshSidePanel(); };
            _sideTabButtons.Add(b);
            tabs.Children.Add(b);
        }
        head.Children.Add(tabs);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        _sideFilter = new TextBox { Margin = new Thickness(8, 2, 8, 6), Padding = new Thickness(6, 4, 6, 4), ToolTip = "Filter" };
        _sideFilter.TextChanged += (_, _) => RefreshSidePanel();
        _sideFilter.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseSidePanel(); e.Handled = true; } };
        DockPanel.SetDock(_sideFilter, Dock.Top);
        root.Children.Add(_sideFilter);

        _sideList = new StackPanel { Margin = new Thickness(6, 0, 6, 8) };
        _sideScroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _sideList };

        // Notes tab (0.14.95): one free-text scratchpad, saved as you type (BrowserSettings.Notes)
        _sideNotes = new TextBox
        {
            Visibility = Visibility.Collapsed,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(8, 0, 8, 8),
            Padding = new Thickness(6, 4, 6, 4),
            BorderThickness = new Thickness(0),
            Background = card,
            Foreground = fg,
            CaretBrush = fg,
            FontSize = 13,
            SpellCheck = { IsEnabled = true },
            ToolTip = "Notes are saved automatically",
        };
        _sideNotes.Text = _settings.Notes ?? "";
        _sideNotes.TextChanged += (_, _) =>
        {
            string t = _sideNotes.Text;
            if (t.Length > 200000) { t = t.Substring(0, 200000); _sideNotes.Text = t; _sideNotes.CaretIndex = t.Length; }
            if (t == (_settings.Notes ?? "")) return;
            _settings.Notes = t;
            QueueSave();
        };
        _sideNotes.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CloseSidePanel(); e.Handled = true; } };

        var bodyGrid = new Grid();
        bodyGrid.Children.Add(_sideScroll);
        bodyGrid.Children.Add(_sideNotes);
        root.Children.Add(bodyGrid);

        _sideHost = new Border
        {
            Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, 10, 10),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Background = bg,
            Child = root,
        };
        if (TryFindResource("BorderSubtleBrush") is Brush bb) _sideHost.BorderBrush = bb;
        Grid.SetColumn(_sideHost, body.ColumnDefinitions.Count - 1);
        body.Children.Add(_sideHost);
        return true;
    }

    private void RefreshSidePanel()
    {
        if (_sideList == null || !_sideOpen) return;
        var (bg, fg, card, subtle) = DialogColors();
        string tab = Array.IndexOf(SideTabs, _settings.SidePanelTab) >= 0 ? _settings.SidePanelTab : SideTabs[0];
        for (int i = 0; i < _sideTabButtons.Count; i++)
            _sideTabButtons[i].FontWeight = SideTabs[i] == tab ? FontWeights.SemiBold : FontWeights.Normal;
        string q = _sideFilter?.Text.Trim() ?? "";

        bool notes = tab == "Notes";
        if (_sideFilter != null) _sideFilter.Visibility = notes ? Visibility.Collapsed : Visibility.Visible;
        if (_sideScroll != null) _sideScroll.Visibility = notes ? Visibility.Collapsed : Visibility.Visible;
        if (_sideNotes != null)
        {
            bool wasHidden = _sideNotes.Visibility != Visibility.Visible;
            _sideNotes.Visibility = notes ? Visibility.Visible : Visibility.Collapsed;
            if (notes && wasHidden)
            {
                string saved = _settings.Notes ?? "";
                if (_sideNotes.Text != saved) _sideNotes.Text = saved;   // pick up a change made in another window
                _sideNotes.CaretIndex = _sideNotes.Text.Length;
                FocusLater(_sideNotes);
            }
        }
        if (notes) return;

        var rows = new List<(string Title, string Sub, string Url, Action? Remove)>();
        if (tab == "Bookmarks")
        {
            foreach (var b in _settings.Bookmarks.ToList())
            {
                if (!WordsMatch(q, b.Title, b.Url, b.Folder)) continue;
                var bm = b;
                rows.Add((string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title, b.Url, b.Url, () => { _settings.Bookmarks.Remove(bm); BookmarksChanged(); }));
                if (rows.Count >= 200) break;
            }
        }
        else if (tab == "Reading list")
        {
            foreach (var r in _settings.ReadingList.OrderBy(x => x.Read).ThenByDescending(x => x.AddedAt).ToList())
            {
                if (!WordsMatch(q, r.Title, r.Url)) continue;
                var re = r;
                rows.Add(((r.Read ? "✓ " : "● ") + (string.IsNullOrWhiteSpace(r.Title) ? r.Url : r.Title), r.Url, r.Url,
                    () => { _settings.ReadingList.Remove(re); QueueSave(); }));
                if (rows.Count >= 200) break;
            }
        }
        else
        {
            foreach (var h in Enumerable.Reverse(_settings.History).ToList())
            {
                if (!WordsMatch(q, h.Title, h.Url)) continue;
                var he = h;
                rows.Add((string.IsNullOrWhiteSpace(h.Title) ? h.Url : h.Title, h.VisitedAt.ToString("g") + " · " + h.Url, h.Url,
                    () => { _settings.History.Remove(he); QueueSave(); }));
                if (rows.Count >= 200) break;
            }
        }

        _sideList.Children.Clear();
        if (rows.Count == 0)
        {
            _sideList.Children.Add(new TextBlock { Text = q.Length > 0 ? "No matches" : "Nothing here yet", Foreground = subtle, Margin = new Thickness(8, 10, 8, 0) });
            return;
        }
        foreach (var row in rows)
        {
            var r = row;
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = r.Title, Foreground = fg, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12.5 });
            text.Children.Add(new TextBlock { Text = r.Sub, Foreground = subtle, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 10.5 });
            var btn = new Button
            {
                Content = text,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 1, 0, 1),
                Cursor = Cursors.Hand,
                ToolTip = r.Url,
            };
            if (TryFindResource("GhostButton") is Style st) btn.Style = st;
            btn.Click += (_, _) =>
            {
                if (tab == "Reading list")
                {
                    var entry = _settings.ReadingList.FirstOrDefault(x => x.Url == r.Url);
                    if (entry != null) { entry.Read = true; QueueSave(); }
                }
                OpenUrlFromPanel(r.Url, (Keyboard.Modifiers & ModifierKeys.Control) != 0);
            };
            var menu = new ContextMenu();
            var openNew = new MenuItem { Header = "Open in new tab" };
            openNew.Click += (_, _) => OpenUrlFromPanel(r.Url, true);
            menu.Items.Add(openNew);
            if (r.Remove != null)
            {
                var rem = new MenuItem { Header = "Remove" };
                rem.Click += (_, _) => { r.Remove(); RefreshSidePanel(); };
                menu.Items.Add(rem);
            }
            btn.ContextMenu = menu;
            btn.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Delete && r.Remove != null) { r.Remove(); RefreshSidePanel(); e.Handled = true; }
            };
            _sideList.Children.Add(btn);
        }
    }
}

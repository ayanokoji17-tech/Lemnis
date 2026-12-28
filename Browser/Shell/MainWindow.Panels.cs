using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;

namespace Lemnis;

/// <summary>One row in a searchable list panel.</summary>
public class PanelItem
{
    public string Title { get; set; } = "";
    public string Subtitle { get; set; } = "";
    public object? Tag { get; set; }
}

// Search-style panels (all built in code, see PROJECT_CONTEXT rule 2):
//   Ctrl+K tab switcher, bookmarks (Ctrl+Shift+B toggles, Ctrl+Shift+O panel), history (Ctrl+Y),
//   downloads (Ctrl+Shift+J), "what is hidden here" (Ctrl+Shift+U), keep site awake (Ctrl+Shift+K),
//   duplicate tab (Ctrl+Shift+Y), paste and go (Ctrl+Shift+V), reload from origin (Ctrl+F5 / Ctrl+Shift+F5),
//   split view cycle (Ctrl+Shift+X).
public partial class MainWindow
{
    private Window? _panel;

    private sealed record TabRef(SpaceInfo? Space, BrowserTab Tab);

    private static bool WordsMatch(string query, params string[] fields)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        foreach (var w in query.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            bool hit = false;
            foreach (var f in fields)
                if (f.Contains(w, StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
            if (!hit) return false;
        }
        return true;
    }

    /// <summary>
    /// Opens a small searchable list window. Enter opens the selected row (Ctrl+Enter = "open in new tab" flag),
    /// Ctrl+Delete removes it when <paramref name="remove"/> is given, Esc closes.
    /// </summary>
    private Window ShowListPanel(string title, string hint, Func<string, List<PanelItem>> query,
        Action<PanelItem, bool> open, Action<PanelItem>? remove = null, bool closeOnDeactivate = false)
    {
        try { _panel?.Close(); } catch { }

        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = title + " · Lemnis",
            Width = 600,
            Height = 520,
            MinWidth = 360,
            MinHeight = 280,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Foreground = fg,
            Icon = Icon,
            FontFamily = FontFamily,
            ShowInTaskbar = false,
        };

        var root = new DockPanel { Margin = new Thickness(12) };
        var box = new TextBox
        {
            Padding = new Thickness(10, 7, 10, 7),
            FontSize = 14,
            Margin = new Thickness(0, 0, 0, 8),
            Background = card,
            Foreground = fg,
            CaretBrush = fg,
            BorderThickness = new Thickness(0),
        };
        DockPanel.SetDock(box, Dock.Top);
        var tip = new TextBlock { Text = hint, FontSize = 11, Foreground = subtle, Margin = new Thickness(2, 8, 0, 0) };
        DockPanel.SetDock(tip, Dock.Bottom);

        var list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = fg,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);

        var tpl = new DataTemplate();
        var col = new FrameworkElementFactory(typeof(StackPanel));
        col.SetValue(FrameworkElement.MarginProperty, new Thickness(4, 3, 4, 3));
        var t1 = new FrameworkElementFactory(typeof(TextBlock));
        t1.SetBinding(TextBlock.TextProperty, new Binding(nameof(PanelItem.Title)));
        t1.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        t1.SetValue(TextBlock.FontSizeProperty, 13.5);
        var t2 = new FrameworkElementFactory(typeof(TextBlock));
        t2.SetBinding(TextBlock.TextProperty, new Binding(nameof(PanelItem.Subtitle)));
        t2.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        t2.SetValue(TextBlock.FontSizeProperty, 11.0);
        t2.SetValue(TextBlock.ForegroundProperty, subtle);
        col.AppendChild(t1);
        col.AppendChild(t2);
        tpl.VisualTree = col;
        list.ItemTemplate = tpl;

        root.Children.Add(box);
        root.Children.Add(tip);
        root.Children.Add(list);
        win.Content = root;

        void Refresh()
        {
            List<PanelItem> items;
            try { items = query(box.Text.Trim()); } catch { items = new List<PanelItem>(); }
            list.ItemsSource = items;
            if (items.Count > 0) list.SelectedIndex = 0;
        }

        void OpenSelected(bool newTab)
        {
            if (list.SelectedItem is not PanelItem it) return;
            win.Close();
            open(it, newTab);
        }

        box.TextChanged += (_, _) => Refresh();
        list.MouseDoubleClick += (_, _) => OpenSelected(false);
        win.PreviewKeyDown += (_, e) =>
        {
            switch (e.Key)
            {
                case Key.Escape:
                    win.Close();
                    e.Handled = true;
                    break;
                case Key.Down:
                    if (list.Items.Count > 0)
                    {
                        list.SelectedIndex = Math.Min(list.Items.Count - 1, list.SelectedIndex + 1);
                        list.ScrollIntoView(list.SelectedItem);
                    }
                    e.Handled = true;
                    break;
                case Key.Up:
                    if (list.Items.Count > 0)
                    {
                        list.SelectedIndex = Math.Max(0, list.SelectedIndex - 1);
                        list.ScrollIntoView(list.SelectedItem);
                    }
                    e.Handled = true;
                    break;
                case Key.Enter:
                    OpenSelected((Keyboard.Modifiers & ModifierKeys.Control) != 0);
                    e.Handled = true;
                    break;
                case Key.Delete:
                    if (remove != null && (Keyboard.Modifiers & ModifierKeys.Control) != 0 && list.SelectedItem is PanelItem it)
                    {
                        int keep = list.SelectedIndex;
                        remove(it);
                        Refresh();
                        if (list.Items.Count > 0) list.SelectedIndex = Math.Min(keep, list.Items.Count - 1);
                        e.Handled = true;
                    }
                    break;
            }
        };

        win.Loaded += (_, _) =>
        {
            Refresh();
            box.Focus();
        };
        win.Closed += (_, _) => { if (ReferenceEquals(_panel, win)) _panel = null; };
        if (closeOnDeactivate)
        {
            bool activated = false;
            win.Activated += (_, _) => activated = true;
            win.Deactivated += (_, _) => { if (activated && win.IsLoaded) { try { win.Close(); } catch { } } };
        }

        _panel = win;
        win.Show();
        return win;
    }

    private void OpenUrlFromPanel(string url, bool newTab)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        bool blank = _active == null || string.IsNullOrEmpty(_active.Url);
        if (newTab && !blank) _ = AddTabAsync(url);
        else _ = NavigateActiveAsync(url);
    }

    // ---------------------------------------------------------------- bookmarks

    private void ToggleBookmark()
    {
        if (_active == null || string.IsNullOrWhiteSpace(_active.Url)
            || _active.Url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
        string url = _active.Url;
        var existing = _settings.Bookmarks.FirstOrDefault(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            _settings.Bookmarks.Remove(existing);
            QueueSave();
            BookmarksChanged();
            ShowToast("Bookmark removed", () => { _settings.Bookmarks.Insert(0, existing); BookmarksChanged(); });
        }
        else
        {
            _settings.Bookmarks.Insert(0, new BookmarkEntry
            {
                Title = string.IsNullOrWhiteSpace(_active.Title) ? url : _active.Title,
                Url = url,
                AddedAt = DateTime.Now,
            });
            BookmarksChanged();
            ShowToast("Bookmarked  ·  Ctrl+Shift+O lists them");
        }
    }

    private void OpenBookmarksPanel()
    {
        ShowListPanel("Bookmarks",
            "Enter opens here · Ctrl+Enter new tab · Ctrl+Delete removes · Ctrl+Shift+B bookmarks the current page",
            q => _settings.Bookmarks
                .Where(b => WordsMatch(q, b.Title, b.Url, b.Folder))
                .Take(300)
                .Select(b => new PanelItem { Title = string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title, Subtitle = b.Url, Tag = b })
                .ToList(),
            (it, newTab) => { if (it.Tag is BookmarkEntry b) OpenUrlFromPanel(b.Url, newTab); },
            it => { if (it.Tag is BookmarkEntry b) { _settings.Bookmarks.Remove(b); BookmarksChanged(); } });
    }

    // ---------------------------------------------------------------- Ctrl+K tab switcher

    private void OpenTabSwitcher()
    {
        ShowListPanel("Open tabs",
            "Type to filter · Enter switches to the tab",
            q =>
            {
                var items = new List<PanelItem>();
                var seen = new HashSet<BrowserTab>();
                foreach (var sp in _spaces.ToList())
                    foreach (var t in sp.Tabs.ToList())
                        if (seen.Add(t)) AddTabRow(items, q, sp, t);
                foreach (var pin in AllPinnedSites())
                    if (pin.LiveTab != null && seen.Add(pin.LiveTab)) AddTabRow(items, q, null, pin.LiveTab);
                return items;
            },
            (it, _unused) =>
            {
                if (it.Tag is TabRef r) _ = ActivateAnywhereAsync(r.Space, r.Tab);
            },
            closeOnDeactivate: true);
    }

    private void AddTabRow(List<PanelItem> items, string q, SpaceInfo? sp, BrowserTab t)
    {
        string title = string.IsNullOrWhiteSpace(t.Title) ? (string.IsNullOrEmpty(t.Url) ? "New tab" : t.Url) : t.Title;
        if (!WordsMatch(q, title, t.Url ?? "")) return;
        string where = t.IsPrivate ? "Private" : (sp?.Name ?? "Pinned");
        string sub = string.IsNullOrEmpty(t.Url) ? where : where + " · " + t.Url;
        items.Add(new PanelItem { Title = title, Subtitle = sub, Tag = new TabRef(sp, t) });
    }

    private async Task ActivateAnywhereAsync(SpaceInfo? sp, BrowserTab tab)
    {
        try
        {
            if (sp != null && sp != _current) await SwitchSpaceAsync(sp);
            CloseOverlays();
            await ActivateTabAsync(tab);
        }
        catch
        {
            // switching is best-effort
        }
    }

    // ---------------------------------------------------------------- history / downloads

    // 0.14.10: replaced by the Downloads window with pause/resume/cancel (MainWindow.Downloads.cs)
    private void OpenDownloadsPanel() => OpenDownloadsWindow();

    // ---------------------------------------------------------------- hidden elements on this site

    private void OpenHiddenHerePanel()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) { ShowToast("Open a site first"); return; }
        if (!_settings.HiddenSelectorsByHost.TryGetValue(host, out var existing) || existing.Count == 0)
        {
            ShowToast("Nothing is hidden on " + host + "  ·  Ctrl+Shift+H hides an element");
            return;
        }
        ShowListPanel("Hidden on " + host,
            "Enter (or Ctrl+Delete) shows that element again",
            q =>
            {
                if (!_settings.HiddenSelectorsByHost.TryGetValue(host, out var list)) return new List<PanelItem>();
                return list.Where(s => WordsMatch(q, s))
                    .Select(s => new PanelItem { Title = s, Subtitle = host, Tag = s })
                    .ToList();
            },
            (it, _) => { if (it.Tag is string s) UndoHiddenSelector(host, s); },
            it => { if (it.Tag is string s) UndoHiddenSelector(host, s); });
    }

    // ---------------------------------------------------------------- keep awake, duplicate, paste and go, hard reload

    private void ToggleKeepAwakeForHost(string? url)
    {
        string host = UrlUtil.HostOf(url);
        if (host.Length == 0) { ShowToast("Open a site first"); return; }
        if (_settings.KeepAwakeSites.Remove(host))
            ShowToast(host + " can sleep again");
        else
        {
            _settings.KeepAwakeSites.Add(host);
            ShowToast("Keeping " + host + " awake: it will not sleep or unload (uses more memory)");
        }
        QueueSave();
    }

    private void TabContextKeepAwake_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t) ToggleKeepAwakeForHost(t.Url);
    }

    private void DuplicateActiveTab()
    {
        if (_active != null && !string.IsNullOrWhiteSpace(_active.Url)) _ = AddTabAsync(_active.Url);
    }

    private void PasteAndGo()
    {
        string text = "";
        try { text = Clipboard.GetText().Trim(); } catch { }
        if (text.Length == 0) { ShowToast("Clipboard has no text"); return; }
        _ = NavigateActiveAsync(text);
    }

    private async void HardReloadActive()
    {
        var core = _active?.View.CoreWebView2;
        if (core == null) return;
        try { await core.CallDevToolsProtocolMethodAsync("Page.reload", "{\"ignoreCache\":true}"); }
        catch { try { core.Reload(); } catch { } }
    }
}

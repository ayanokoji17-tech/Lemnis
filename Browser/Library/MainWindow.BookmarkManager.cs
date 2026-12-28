using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Bookmarks manager (0.14.90, queue 6 item 65). Page menu "Bookmarks manager…", >bookmarkmanager / >managebookmarks.
// One window: folders on the left (All, Bookmarks bar, then every folder name), the bookmarks of the chosen folder on the
// right with a filter box. Buttons: Open (double-click too), Edit (title, then address), Move to (folder menu, or a new
// folder), Up / Down (order inside a folder; this is the order on the bookmarks bar), Delete (also the Delete key),
// Rename folder, Delete folder (asks first), Remove duplicates (same address, first one kept). Folders are only names on the
// bookmarks (BookmarkEntry.Folder), so an empty folder does not exist. Reordering is by the Up/Down buttons, not by drag.
public partial class MainWindow
{
    private const string BmAll = "\u0001all";
    private Window? _bmWin;
    private ListBox? _bmFolders;
    private ListBox? _bmList;
    private TextBox? _bmFilter;
    private TextBlock? _bmStatus;
    private string _bmFolder = BmAll;

    private void OpenBookmarkManager()
    {
        if (_bmWin != null) { try { _bmWin.Activate(); return; } catch { _bmWin = null; } }
        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = "Bookmarks manager",
            Owner = this,
            Width = 900,
            Height = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
        };
        _bmWin = win;
        win.Closed += (_, _) => { _bmWin = null; };

        var grid = new Grid { Margin = new Thickness(12) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // left: folders
        var left = new DockPanel();
        var renameF = MakeDialogButton("Rename folder");
        var deleteF = MakeDialogButton("Delete folder");
        var leftButtons = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        deleteF.Margin = new Thickness(0, 6, 0, 0);
        leftButtons.Children.Add(renameF);
        leftButtons.Children.Add(deleteF);
        DockPanel.SetDock(leftButtons, Dock.Bottom);
        left.Children.Add(leftButtons);
        _bmFolders = new ListBox();
        left.Children.Add(_bmFolders);
        Grid.SetColumn(left, 0);
        grid.Children.Add(left);

        // right: filter, list, buttons, status
        var right = new DockPanel();
        _bmFilter = new TextBox { Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 8), ToolTip = "Filter by title or address" };
        DockPanel.SetDock(_bmFilter, Dock.Top);
        right.Children.Add(_bmFilter);

        _bmStatus = new TextBlock { Foreground = subtle, Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(_bmStatus, Dock.Bottom);
        right.Children.Add(_bmStatus);

        var bar = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
        Button Btn(string t, Action a)
        {
            var b = MakeDialogButton(t);
            b.Margin = new Thickness(0, 0, 6, 6);
            b.Click += (_, _) => a();
            bar.Children.Add(b);
            return b;
        }
        Btn("Open", () => BmOpenSelected());
        Btn("Edit…", () => BmEditSelected());
        var moveBtn = Btn("Move to…", () => { });
        Btn("Up", () => BmMoveOrder(-1));
        Btn("Down", () => BmMoveOrder(1));
        Btn("Delete", () => BmDeleteSelected());
        Btn("Remove duplicates", () => BmRemoveDuplicates());
        DockPanel.SetDock(bar, Dock.Bottom);
        right.Children.Add(bar);

        _bmList = new ListBox { SelectionMode = SelectionMode.Extended };
        right.Children.Add(_bmList);
        Grid.SetColumn(right, 2);
        grid.Children.Add(right);
        win.Content = grid;

        moveBtn.Click += (_, _) => BmShowMoveMenu(moveBtn);
        _bmFolders.SelectionChanged += (_, _) =>
        {
            if (_bmFolders.SelectedItem is ListBoxItem li && li.Tag is string f) { _bmFolder = f; BmRefreshList(); }
        };
        _bmFilter.TextChanged += (_, _) => BmRefreshList();
        _bmList.MouseDoubleClick += (_, _) => BmOpenSelected();
        _bmList.KeyDown += (_, e) => { if (e.Key == Key.Delete) { BmDeleteSelected(); e.Handled = true; } };
        renameF.Click += (_, _) => BmRenameFolder();
        deleteF.Click += (_, _) => BmDeleteFolder();

        BmRefreshFolders();
        win.Show();
    }

    private IEnumerable<string> BmFolderNames() =>
        _settings.Bookmarks.Select(b => b.Folder).Where(f => !string.IsNullOrEmpty(f)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(f => f);

    private void BmRefreshFolders()
    {
        if (_bmFolders == null) return;
        var names = BmFolderNames().ToList();
        if (_bmFolder != BmAll && _bmFolder != "" && !names.Contains(_bmFolder, StringComparer.OrdinalIgnoreCase)) _bmFolder = BmAll;
        _bmFolders.Items.Clear();
        ListBoxItem Make(string label, string tag, int count)
            => new ListBoxItem { Content = $"{label}  ({count})", Tag = tag };
        var items = new List<ListBoxItem> {
            Make("All bookmarks", BmAll, _settings.Bookmarks.Count),
            Make("Bookmarks bar", "", _settings.Bookmarks.Count(b => b.Folder == "")),
        };
        foreach (var n in names) items.Add(Make(n, n, _settings.Bookmarks.Count(b => string.Equals(b.Folder, n, StringComparison.OrdinalIgnoreCase))));
        foreach (var it in items) _bmFolders.Items.Add(it);
        var sel = items.FirstOrDefault(i => (string)i.Tag == _bmFolder) ?? items[0];
        _bmFolders.SelectedItem = sel;   // fires SelectionChanged, which refreshes the list
        BmRefreshList();
    }

    private IEnumerable<BookmarkEntry> BmVisible()
    {
        string q = _bmFilter?.Text.Trim() ?? "";
        foreach (var b in _settings.Bookmarks)
        {
            if (_bmFolder != BmAll && !string.Equals(b.Folder, _bmFolder, StringComparison.OrdinalIgnoreCase)) continue;
            if (!WordsMatch(q, b.Title, b.Url, b.Folder)) continue;
            yield return b;
        }
    }

    private void BmRefreshList()
    {
        if (_bmList == null) return;
        var keep = _bmList.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag).OfType<BookmarkEntry>().ToHashSet();
        _bmList.Items.Clear();
        int n = 0;
        foreach (var b in BmVisible())
        {
            string title = string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title;
            string where = b.Folder.Length == 0 ? "" : "  [" + b.Folder + "]";
            var li = new ListBoxItem { Content = title + where + "   —   " + b.Url, Tag = b, ToolTip = b.Url };
            _bmList.Items.Add(li);
            if (keep.Contains(b)) li.IsSelected = true;
            n++;
        }
        if (_bmStatus != null) _bmStatus.Text = n + " bookmark" + (n == 1 ? "" : "s") + " shown";
    }

    private List<BookmarkEntry> BmSelected() =>
        _bmList?.SelectedItems.OfType<ListBoxItem>().Select(i => i.Tag).OfType<BookmarkEntry>().ToList() ?? new();

    private void BmOpenSelected()
    {
        var sel = BmSelected();
        if (sel.Count == 0) return;
        bool first = true;
        foreach (var b in sel.Take(30))
        {
            if (first && sel.Count == 1) OpenUrlFromPanel(b.Url, false);
            else _ = AddTabAsync(b.Url);
            first = false;
        }
    }

    private void BmEditSelected()
    {
        var sel = BmSelected();
        if (sel.Count != 1) { if (_bmStatus != null) _bmStatus.Text = "Select one bookmark to edit"; return; }
        var b = sel[0];
        string? t = AskText("Edit bookmark", "Title:", b.Title, 420);
        if (t == null) return;
        string? u = AskText("Edit bookmark", "Address:", b.Url, 420);
        if (u == null) return;
        b.Title = t;
        b.Url = u;
        BookmarksChanged();
        BmRefreshFolders();
    }

    private void BmShowMoveMenu(FrameworkElement anchor)
    {
        var sel = BmSelected();
        if (sel.Count == 0) { if (_bmStatus != null) _bmStatus.Text = "Select the bookmarks to move first"; return; }
        var menu = new ContextMenu { PlacementTarget = anchor, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string header, string folder)
        {
            var mi = new MenuItem { Header = header.Replace("_", "__") };
            mi.Click += (_, _) => { foreach (var b in sel) b.Folder = folder; BookmarksChanged(); BmRefreshFolders(); };
            menu.Items.Add(mi);
        }
        Add("Bookmarks bar", "");
        foreach (var f in BmFolderNames()) Add(f, f);
        var nf = new MenuItem { Header = "New folder…" };
        nf.Click += (_, _) =>
        {
            string? name = AskText("New folder", "Folder name:", "");
            if (name == null) return;
            foreach (var b in sel) b.Folder = name;
            BookmarksChanged(); BmRefreshFolders();
        };
        menu.Items.Add(nf);
        menu.IsOpen = true;
    }

    private void BmMoveOrder(int dir)
    {
        var sel = BmSelected();
        if (sel.Count != 1) return;
        var b = sel[0];
        var list = _settings.Bookmarks;
        int i = list.IndexOf(b);
        int j = i + dir;
        while (j >= 0 && j < list.Count && !string.Equals(list[j].Folder, b.Folder, StringComparison.OrdinalIgnoreCase)) j += dir;
        if (j < 0 || j >= list.Count) return;
        list.RemoveAt(i);
        list.Insert(j, b);
        BookmarksChanged();
        BmRefreshList();
    }

    private void BmDeleteSelected()
    {
        var sel = BmSelected();
        if (sel.Count == 0) return;
        if (sel.Count >= 5 && MessageBox.Show(_bmWin ?? this, $"Delete {sel.Count} bookmarks?", "Lemnis", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var b in sel) _settings.Bookmarks.Remove(b);
        BookmarksChanged();
        BmRefreshFolders();
    }

    private void BmRemoveDuplicates()
    {
        static string Key(string u) => u.Trim().TrimEnd('/').ToLowerInvariant();
        var seen = new HashSet<string>();
        var dupes = new List<BookmarkEntry>();
        foreach (var b in _settings.Bookmarks) if (!seen.Add(Key(b.Url))) dupes.Add(b);
        if (dupes.Count == 0) { if (_bmStatus != null) _bmStatus.Text = "No duplicates found"; return; }
        if (MessageBox.Show(_bmWin ?? this, $"Remove {dupes.Count} duplicate bookmark{(dupes.Count == 1 ? "" : "s")} (same address; the first one is kept)?",
                "Lemnis", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        foreach (var b in dupes) _settings.Bookmarks.Remove(b);
        BookmarksChanged();
        BmRefreshFolders();
        if (_bmStatus != null) _bmStatus.Text = $"Removed {dupes.Count} duplicate{(dupes.Count == 1 ? "" : "s")}";
    }

    private void BmRenameFolder()
    {
        if (_bmFolder == BmAll || _bmFolder == "") { if (_bmStatus != null) _bmStatus.Text = "Choose a folder to rename"; return; }
        string old = _bmFolder;
        string? name = AskText("Rename folder", "New name for the folder \"" + old + "\" (an existing name merges them):", old);
        if (name == null || name == old) return;
        foreach (var b in _settings.Bookmarks.Where(b => string.Equals(b.Folder, old, StringComparison.OrdinalIgnoreCase))) b.Folder = name;
        _bmFolder = name;
        BookmarksChanged();
        BmRefreshFolders();
    }

    private void BmDeleteFolder()
    {
        if (_bmFolder == BmAll || _bmFolder == "") { if (_bmStatus != null) _bmStatus.Text = "Choose a folder to delete"; return; }
        string f = _bmFolder;
        var inside = _settings.Bookmarks.Where(b => string.Equals(b.Folder, f, StringComparison.OrdinalIgnoreCase)).ToList();
        if (MessageBox.Show(_bmWin ?? this, $"Delete the folder \"{f}\" and its {inside.Count} bookmark{(inside.Count == 1 ? "" : "s")}?",
                "Lemnis", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        foreach (var b in inside) _settings.Bookmarks.Remove(b);
        _bmFolder = BmAll;
        BookmarksChanged();
        BmRefreshFolders();
    }
}

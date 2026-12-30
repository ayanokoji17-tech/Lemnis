using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Text.Json;

namespace Lemnis;

// Bookmarks (0.14.14): one level of folders, star button, bookmarks bar, Chrome/Edge import.
public partial class MainWindow
{
    private Button? _starButton;
    private Border? _bookmarkBar;
    private WrapPanel? _bookmarkItems;

    private BookmarkEntry? ActiveBookmark() => _active == null ? null
        : _settings.Bookmarks.FirstOrDefault(b => string.Equals(b.Url, _active.Url, StringComparison.OrdinalIgnoreCase));

    private Button BarButton(string text)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 2, 2, 2), Height = 24, MaxWidth = 180, Focusable = false, Cursor = System.Windows.Input.Cursors.Hand };
        if (TryFindResource("GhostButton") is Style st) b.Style = st;
        return b;
    }

    private void UpdateStar()
    {
        UpdateHomeButton();   // MainWindow.Home.cs
        UpdateMicButton();    // MainWindow.Voice.cs
        if (_starButton == null)
        {
            _starButton = BarButton("");
            _starButton.FontFamily = SiteIconFont;
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_starButton, true);
            _starButton.Click += (_, _) => OnStarClicked();
            TopNavArrows.Children.Add(_starButton);
            RefreshBookmarkBar();
        }
        bool page = _active != null && !string.IsNullOrEmpty(_active.Url) && !IsStartPageUrl(_active.Url);
        _starButton.Visibility = page ? Visibility.Visible : Visibility.Collapsed;
        _starButton.Content = ActiveBookmark() != null ? "\uE735" : "\uE734";
        _starButton.ToolTip = "Bookmark this page";
        HorizontalStarButton.Visibility = page ? Visibility.Visible : Visibility.Collapsed;
        HorizontalStarButton.Content = ActiveBookmark() != null ? "\uE735" : "\uE734";
    }

    private void BookmarksChanged()
    {
        QueueSave();
        UpdateStar();
        RefreshBookmarkBar();
    }

    private void OnStarClicked()
    {
        var mark = ActiveBookmark();
        if (mark == null) { ToggleBookmark(); return; }
        var menu = new ContextMenu { PlacementTarget = _starButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Add(string header, Action action, bool check = false)
        {
            var mi = new MenuItem { Header = header, IsChecked = check };
            mi.Click += (_, _) => action();
            menu.Items.Add(mi);
        }
        void MoveTo(string folder) { mark.Folder = folder; BookmarksChanged(); }
        Add("Bookmarks bar", () => MoveTo(""), mark.Folder == "");
        foreach (var f in _settings.Bookmarks.Select(b => b.Folder).Where(f => f != "").Distinct().ToList())
            Add(f.Replace("_", "__"), () => MoveTo(f), mark.Folder == f);
        Add("New folder…", () => { var name = AskFolderName(); if (name.Length > 0) MoveTo(name); });
        menu.Items.Add(new Separator());
        Add("Remove bookmark", ToggleBookmark);
        menu.IsOpen = true;
    }

    private string AskFolderName()
    {
        var box = new TextBox { Margin = new Thickness(0, 0, 0, 10) };
        var ok = MakeDialogButton("Create");
        ok.IsDefault = true;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(box);
        panel.Children.Add(ok);
        var win = new Window { Title = "New folder", Owner = this, Content = panel, Background = DialogColors().Bg, Width = 300,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ok.Click += (_, _) => win.DialogResult = true;
        win.Loaded += (_, _) => box.Focus();
        return win.ShowDialog() == true ? box.Text.Trim() : "";
    }

    private void RefreshBookmarkBar()
    {
        if (_bookmarkBar == null)
        {
            if (WebArea.Parent is not Grid host) return;
            _bookmarkItems = new WrapPanel { Margin = new Thickness(6, 0, 6, 0) };
            _bookmarkBar = new Border { Child = _bookmarkItems, Height = 28, VerticalAlignment = VerticalAlignment.Top, ClipToBounds = true };
            _bookmarkBar.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            host.Children.Insert(host.Children.IndexOf(WebArea) + 1, _bookmarkBar);
            EnsureBookmarkMore();   // MainWindow.BookmarkOverflow.cs
        }
        bool show = _settings.ShowBookmarksBar && !_pageFullscreen;
        _bookmarkBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        var m = WebArea.Margin;
        WebArea.Margin = new Thickness(m.Left, show ? 28 : m.Left, m.Right, m.Bottom);
        _bookmarkItems!.Children.Clear();
        if (!show) return;

        static string Name(BookmarkEntry b) => (string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title).Replace("_", "__");
        foreach (var folder in _settings.Bookmarks.Select(b => b.Folder).Where(f => f != "").Distinct().Take(20))
        {
            var button = BarButton("\U0001F4C1 " + folder.Replace("_", "__"));
            button.Tag = folder;
            button.Click += (_, _) =>
            {
                var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = 400 };
                foreach (var b in _settings.Bookmarks.Where(b => b.Folder == folder))
                {
                    var mi = new MenuItem { Header = Name(b) };
                    mi.Click += (_, _) => OpenUrlFromPanel(b.Url, false);
                    menu.Items.Add(mi);
                }
                menu.IsOpen = true;
            };
            _bookmarkItems.Children.Add(button);
        }
        foreach (var b in _settings.Bookmarks.Where(b => b.Folder == "").Take(40))
        {
            var button = BarButton(Name(b));
            button.Tag = b;
            button.ToolTip = b.Url + "\nRight-click to remove";
            button.Click += (_, _) => OpenUrlFromPanel(b.Url, false);
            button.MouseRightButtonUp += (_, _) => { _settings.Bookmarks.Remove(b); BookmarksChanged(); };
            _bookmarkItems.Children.Add(button);
        }
        UpdateBookmarkOverflow();
    }

    private void ToggleBookmarkBar()
    {
        _settings.ShowBookmarksBar = !_settings.ShowBookmarksBar;
        BookmarksChanged();
    }

    private int ImportBookmarkTree(JsonElement node, string folder)
    {
        if (node.ValueKind != JsonValueKind.Object) return 0;
        int added = 0;
        string name = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
        if (node.TryGetProperty("url", out var u))
        {
            string url = u.GetString() ?? "";
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !_settings.Bookmarks.Any(b => b.Url == url))
            {
                _settings.Bookmarks.Add(new BookmarkEntry { Title = name, Url = url, Folder = folder });
                added++;
            }
        }
        if (node.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
            foreach (var kid in kids.EnumerateArray())
            {
                bool isFolder = kid.TryGetProperty("children", out _);
                added += ImportBookmarkTree(kid, isFolder && kid.TryGetProperty("name", out var k) ? k.GetString() ?? folder : folder);
            }
        return added;
    }
}

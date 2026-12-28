using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Bookmarks bar overflow (0.14.64): bookmarks and folders that do not fit on the bar's single row are no longer just cut off;
// a "»" button at the right edge opens a menu with them (folders keep their sub-menus). Each bar button carries its
// folder name (string) or BookmarkEntry in Tag; after every layout change (bar resized, bookmarks changed) the buttons that wrapped
// to a second row are the overflow.
public partial class MainWindow
{
    private Button? _bookmarkMore;
    private List<FrameworkElement> _bookmarkOverflow = new();

    /// <summary>Called by RefreshBookmarkBar after it created the bar: puts the "»" button next to the wrap panel.</summary>
    private void EnsureBookmarkMore()
    {
        if (_bookmarkBar is null || _bookmarkItems is null || _bookmarkMore != null) return;
        _bookmarkMore = BarButton("»");
        _bookmarkMore.ToolTip = "More bookmarks";
        _bookmarkMore.Visibility = Visibility.Collapsed;
        _bookmarkMore.Click += (_, _) => ShowBookmarkOverflowMenu();
        var dock = new DockPanel();
        DockPanel.SetDock(_bookmarkMore, Dock.Right);
        dock.Children.Add(_bookmarkMore);
        _bookmarkBar.Child = null;
        dock.Children.Add(_bookmarkItems);
        _bookmarkBar.Child = dock;
        _bookmarkBar.SizeChanged += (_, _) => UpdateBookmarkOverflow();
    }

    private void UpdateBookmarkOverflow()
    {
        if (_bookmarkItems is null || _bookmarkMore is null) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                _bookmarkItems.UpdateLayout();
                _bookmarkOverflow = _bookmarkItems.Children.OfType<FrameworkElement>()
                    .Where(c => c.TranslatePoint(new Point(0, 0), _bookmarkItems).Y > 8).ToList();
                _bookmarkMore.Visibility = _bookmarkOverflow.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                if (_bookmarkOverflow.Count > 0)
                {
                    // the "»" button took room: wrap again and recount
                    _bookmarkBar?.UpdateLayout();
                    _bookmarkOverflow = _bookmarkItems.Children.OfType<FrameworkElement>()
                        .Where(c => c.TranslatePoint(new Point(0, 0), _bookmarkItems).Y > 8).ToList();
                }
            }
            catch { }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ShowBookmarkOverflowMenu()
    {
        var menu = new ContextMenu { PlacementTarget = _bookmarkMore, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom, MaxHeight = 450 };
        foreach (var el in _bookmarkOverflow)
        {
            if (el.Tag is string folder)
            {
                var sub = new MenuItem { Header = "\U0001F4C1 " + folder.Replace("_", "__") };
                foreach (var b in _settings.Bookmarks.Where(b => b.Folder == folder))
                {
                    var mi = new MenuItem { Header = (string.IsNullOrWhiteSpace(b.Title) ? b.Url : b.Title).Replace("_", "__") };
                    var url = b.Url;
                    mi.Click += (_, _) => OpenUrlFromPanel(url, false);
                    sub.Items.Add(mi);
                }
                menu.Items.Add(sub);
            }
            else if (el.Tag is BookmarkEntry be)
            {
                var mi = new MenuItem { Header = (string.IsNullOrWhiteSpace(be.Title) ? be.Url : be.Title).Replace("_", "__"), ToolTip = be.Url };
                var url = be.Url;
                mi.Click += (_, _) => OpenUrlFromPanel(url, false);
                menu.Items.Add(mi);
            }
        }
        menu.IsOpen = true;
    }
}

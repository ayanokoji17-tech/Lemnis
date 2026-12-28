using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Drag a tab out of the tab list onto the page to split it (rewritten in 0.14.69, Arc / Zen style). The page under the
// pointer is cut by its two diagonals into a left, right, top and bottom zone; the dragged page takes THAT half:
//   left / right / top / bottom  -> half of the page under the pointer
//   a corner (page with 2 panes at most) -> a quarter of it
// Works on every pane, so repeated drops give 3 and 4 panes: no mode to choose. A full split (4 pages) takes no more drops.
// WebView2 is an HWND (WPF cannot draw over it), so WebArea is hidden while dragging and SplitDropOverlay shows the
// pages as cards plus a faint theme-coloured preview of where the dragged page will go. Esc or dropping elsewhere cancels.
public partial class MainWindow
{
    private const string TabDragFormat = "Lemnis.Tab";
    private const string TabDragWindowFormat = "Lemnis.TabSource";
    private sealed record TabDragPayload(MainWindow SourceWindow, BrowserTab Tab);
    private Point _tabDragStart;
    private BrowserTab? _tabDragCandidate;
    private BrowserTab? _activeBeforeTabPress;
    private bool _tabDragging;
    private bool _tabDropAccepted;
    private bool _dropAsWindow;          // dropped on the "new window" zone (works when the window is maximised)
    private Border? _newWindowZone;
    private SplitDrop? _dropTarget;
    private readonly string?[] _panePendingUrl = new string?[5];

    private void WireSplitDrag()
    {
        foreach (var list in new[] { TabList, TopTabList, IconTabList })
        {
            list.PreviewMouseLeftButtonDown += TabList_PreviewMouseDown;
            list.PreviewMouseMove += TabList_PreviewMouseMove;
            list.PreviewMouseLeftButtonUp += (s, e) => { _tabDragCandidate = null; if (_reordering) { EndReorder(true); e.Handled = true; } };
            list.LostMouseCapture += (s, e) => { if (_reordering && ReferenceEquals(s, _reorderList)) EndReorder(false); };
        }
        // a right-click only opens the tab's menu: it must not also switch to that tab / Space
        foreach (var list in new ItemsControl[] { TabList, TopTabList, IconTabList, SpaceList })
            list.PreviewMouseRightButtonDown += TabList_PreviewRightDown;
        WireTabReorder();
        WirePinDrop();   // MainWindow.PinDrop.cs
        WireSplit();
        SplitDropOverlay.DragEnter += SplitDrop_DragOver;
        SplitDropOverlay.DragOver += SplitDrop_DragOver;
        SplitDropOverlay.DragLeave += (s, e) => { _dropTarget = null; ShowDropPreview(null); };
        SplitDropOverlay.Drop += SplitDrop_Drop;
        BuildNewWindowZone();
    }

    // Drag a tab to the pill at the top of the page to open it in its own window. Letting go outside the app window does the
    // same, but a maximised window has no "outside", so the pill is the dependable way.
    private void BuildNewWindowZone()
    {
        var label = new TextBlock { Text = "Drop here to open in a new window", FontSize = 13, FontWeight = FontWeights.SemiBold };
        label.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        _newWindowZone = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 18, 0, 0), Padding = new Thickness(22, 12, 22, 12), CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1), AllowDrop = true, Visibility = Visibility.Collapsed, Child = label,
        };
        ResetNewWindowZoneLook();
        _newWindowZone.DragEnter += NewWindowZone_DragOver;
        _newWindowZone.DragOver += NewWindowZone_DragOver;
        _newWindowZone.DragLeave += (s, e) => { e.Handled = true; ResetNewWindowZoneLook(); };
        _newWindowZone.Drop += (s, e) =>
        {
            e.Handled = true;
            if (!e.Data.GetDataPresent(TabDragFormat) || e.Data.GetData(TabDragFormat) is not BrowserTab t || t.IsPrivate) return;
            _dropTarget = null;
            _dropAsWindow = true;
            _tabDropAccepted = true;
        };
        SplitDropOverlay.Children.Add(_newWindowZone);
    }

    private void ResetNewWindowZoneLook()
    {
        if (_newWindowZone is null) return;
        _newWindowZone.BorderThickness = new Thickness(1);
        _newWindowZone.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        _newWindowZone.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
    }

    private void NewWindowZone_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        bool ok = e.Data.GetDataPresent(TabDragFormat) && e.Data.GetData(TabDragFormat) is BrowserTab t && !t.IsPrivate;
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        if (!ok || _newWindowZone is null) return;
        _dropTarget = null;
        ShowDropPreview(null);
        var (gs, ge, angle, _) = BrowserGradientColors();
        _newWindowZone.BorderThickness = new Thickness(2);
        _newWindowZone.BorderBrush = new LinearGradientBrush(gs, ge, angle);
    }

    private void TabList_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        _tabDragCandidate = null;
        if (sender is not ItemsControl list || e.OriginalSource is not DependencyObject src) return;
        if (ItemsControl.ContainerFromElement(list, src) is not ListBoxItem item) return;
        if (item.DataContext is not BrowserTab tab) return;
        if (IsInsideButton(src, item)) return;   // close / mute buttons keep working
        _tabDragCandidate = tab;
        _activeBeforeTabPress = _active;          // the list selects (activates) the tab on mouse down
        _tabDragStart = e.GetPosition(this);
    }

    private static bool IsInsideButton(DependencyObject? d, DependencyObject stop)
    {
        while (d != null && d != stop)
        {
            if (d is ButtonBase) return true;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private void TabList_PreviewRightDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is ItemsControl list && e.OriginalSource is DependencyObject src && ItemsControl.ContainerFromElement(list, src) is ListBoxItem)
            e.Handled = true;   // the menu still opens on button release; the item is just not selected
    }

    private void TabList_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (_tabDragging) return;
        if (_reordering) { ContinueReorder(e); return; }
        if (_tabDragCandidate is null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _tabDragCandidate = null; return; }
        var p = e.GetPosition(this);
        double dx = Math.Abs(p.X - _tabDragStart.X), dy = Math.Abs(p.Y - _tabDragStart.Y);
        if (dx < 12 && dy < 12) return;
        var tab = _tabDragCandidate;
        _tabDragCandidate = null;
        if (AnyOverlayOpen() || _pageFullscreen) return;
        // along the list = move the tab up / down (left / right) inside it; across = pull it out (split view / own window)
        if (sender is ItemsControl list)
        {
            bool along = IsHorizontalTabList(list) ? dx >= dy : dy >= dx;
            if (along && BeginReorder(list, tab, e)) return;
        }
        BeginTabDrag((DependencyObject)sender, tab);
    }

    /// <summary>Where a dropped tab goes: split leaf Target; edge = half (Side = left|right, NewFirst = left/top), Corner = a quarter.</summary>
    private sealed record SplitDrop(int Target, bool Side, bool NewFirst, bool Corner, bool QuadLeft, bool QuadTop, Rect Preview, string Label);

    private async void BeginTabDrag(DependencyObject source, BrowserTab tab)
    {
        _tabDragging = true;
        _tabDropAccepted = false;
        _dropAsWindow = false;
        _dropTarget = null;
        // Keep the page you were on in view (pressing the tab had already switched to it), with a picture of it
        // behind the drop zones, because WPF cannot draw over the live WebView2.
        try
        {
            var before = _activeBeforeTabPress;
            if (before != null && before != tab && _active == tab) await ActivateTabAsync(before);
            var core = _active?.View.CoreWebView2;
            if (core != null && _splitRoot is null && !string.IsNullOrEmpty(_active?.Url))
            {
                using var shot = new MemoryStream();
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg, shot);
                shot.Position = 0;
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = shot;
                image.EndInit();
                SplitDropOverlay.Background = new ImageBrush(image) { Stretch = Stretch.Fill };
            }
        }
        catch { /* no picture: the plain background is used */ }
        if (Mouse.LeftButton != MouseButtonState.Pressed)   // released while we were getting ready
        {
            _tabDragging = false;
            SplitDropOverlay.SetResourceReference(Panel.BackgroundProperty, "SurfaceBrush");
            return;
        }
        // the shaded drop area uses the browser's own theme gradient, faintly see-through (like Arc / Zen)
        var (gStart, gEnd, gAngle, _) = BrowserGradientColors();
        SplitDropPreview.Background = new LinearGradientBrush(gStart, gEnd, gAngle) { Opacity = 0.30 };
        SplitDropPreview.BorderBrush = new LinearGradientBrush(gStart, gEnd, gAngle) { Opacity = 0.65 };
        WebArea.Visibility = Visibility.Hidden;
        SplitDropOverlay.Visibility = Visibility.Visible;
        if (_newWindowZone != null) { ResetNewWindowZoneLook(); _newWindowZone.Visibility = tab.IsPrivate ? Visibility.Collapsed : Visibility.Visible; }
        SplitDropOverlay.UpdateLayout();
        DrawDropCells();
        ShowDropPreview(null);

        bool tornOff = false;
        try
        {
            PinDropHint(true);
            var data = new DataObject();
            data.SetData(TabDragFormat, tab);
            data.SetData(TabDragWindowFormat, new TabDragPayload(this, tab));
            var effect = DragDrop.DoDragDrop(source, data, DragDropEffects.Move);
            if (effect == DragDropEffects.None && !_tabDropAccepted && CursorOutsideWindow()) tornOff = true;   // 0.14.47
        }
        catch
        {
            _tabDropAccepted = false;
        }
        finally
        {
            PinDropHint(false);
            _tabDragging = false;
            SplitDropOverlay.Visibility = Visibility.Collapsed;
            if (_newWindowZone != null) _newWindowZone.Visibility = Visibility.Collapsed;
            SplitDropPreview.Visibility = Visibility.Collapsed;
            SplitDropCells.Children.Clear();
            SplitDropOverlay.SetResourceReference(Panel.BackgroundProperty, "SurfaceBrush");   // frees the picture
            if (!AnyOverlayOpen()) WebArea.Visibility = Visibility.Visible;
        }

        if (tornOff || _dropAsWindow) { _dropAsWindow = false; _ = PopOutTabAsync(tab); return; }   // dropped outside the window: own window (MainWindow.Windows.cs)
        var drop = _dropTarget;
        _dropTarget = null;
        if (_tabDropAccepted && drop != null)
            _ = ApplyTabDropAsync(tab, drop);
    }

    /// <summary>The split pages as faint cards while dragging (the real pages are hidden behind WPF-only drop zones).</summary>
    private void DrawDropCells()
    {
        SplitDropCells.Children.Clear();
        if (_splitRoot is null) return;
        foreach (var leaf in SplitLeaves(_splitRoot))
        {
            string name = leaf.Leaf == 1 ? (string.IsNullOrWhiteSpace(_active?.Title) ? "This page" : _active!.Title) : UrlUtil.HostOf(PaneCurrentUrl(leaf.Leaf) ?? "");
            if (string.IsNullOrWhiteSpace(name)) name = "Empty pane";
            var card = new Border
            {
                Width = Math.Max(1, leaf.Area.Width), Height = Math.Max(1, leaf.Area.Height), CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10) }
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
            ((TextBlock)card.Child).SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
            Canvas.SetLeft(card, leaf.Area.X);
            Canvas.SetTop(card, leaf.Area.Y);
            SplitDropCells.Children.Add(card);
        }
    }

    private List<(int id, Rect area)> LeafAreas()
    {
        double w = SplitDropOverlay.ActualWidth, h = SplitDropOverlay.ActualHeight;
        if (_splitRoot is null) return new() { (1, new Rect(0, 0, w, h)) };
        return SplitLeaves(_splitRoot).Select(l => (l.Leaf, l.Area)).ToList();
    }

    /// <summary>Which split a drop at this point makes (null = nothing: over a divider, or the split is full).</summary>
    private SplitDrop? ZoneAt(Point p)
    {
        double w = SplitDropOverlay.ActualWidth, h = SplitDropOverlay.ActualHeight;
        if (w < 40 || h < 40) return null;
        var leaves = LeafAreas();
        int count = leaves.Count;
        if (count >= 4) return null;
        var hit = leaves.FirstOrDefault(l => l.area.Contains(p));
        if (hit.id == 0) return null;
        int id = hit.id;
        Rect a = hit.area;
        if (a.Width < 80 || a.Height < 60) return null;
        double rx = (p.X - a.X) / a.Width, ry = (p.Y - a.Y) / a.Height;
        double gap = 3;

        bool corner = count <= 2 && (rx < 0.22 || rx > 0.78) && (ry < 0.22 || ry > 0.78);
        if (corner)
        {
            bool left = rx < 0.5, top = ry < 0.5;
            var q = new Rect(a.X + (left ? 0 : a.Width / 2), a.Y + (top ? 0 : a.Height / 2), a.Width / 2, a.Height / 2);
            q.Inflate(-gap, -gap);
            return new SplitDrop(id, true, left, true, left, top, q,
                top ? (left ? "Top left" : "Top right") : (left ? "Bottom left" : "Bottom right"));
        }
        double dx = Math.Min(rx, 1 - rx), dy = Math.Min(ry, 1 - ry);
        bool vertical = dy < dx;   // nearest edge decides: the diagonals cut the page into four triangles
        if (vertical)
        {
            bool top = ry < 0.5;
            var r = new Rect(a.X, a.Y + (top ? 0 : a.Height / 2), a.Width, a.Height / 2);
            r.Inflate(-gap, -gap);
            return new SplitDrop(id, false, top, false, false, top, r, top ? "Split top" : "Split bottom");
        }
        else
        {
            bool left = rx < 0.5;
            var r = new Rect(a.X + (left ? 0 : a.Width / 2), a.Y, a.Width / 2, a.Height);
            r.Inflate(-gap, -gap);
            return new SplitDrop(id, true, left, false, left, false, r, left ? "Split left" : "Split right");
        }
    }

    private void ShowDropPreview(SplitDrop? z)
    {
        if (z is null)
        {
            SplitDropPreview.Visibility = Visibility.Collapsed;
            SplitDropHint.Text = SplitLeafCount >= 4
                ? "Split view is full (4 pages)"
                : "Drop on a side to split · drop in a corner for a quarter";
            return;
        }
        SplitDropPreview.Margin = new Thickness(z.Preview.X, z.Preview.Y, 0, 0);
        SplitDropPreview.Width = Math.Max(0, z.Preview.Width);
        SplitDropPreview.Height = Math.Max(0, z.Preview.Height);
        SplitDropPreview.Visibility = Visibility.Visible;
        SplitDropLabel.Text = z.Label;
        SplitDropHint.Text = z.Corner ? "A quarter of the page" : "Half of the page";
    }

    private void SplitDrop_DragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.Data.GetDataPresent(TabDragFormat)) { e.Effects = DragDropEffects.None; return; }
        var z = ZoneAt(e.GetPosition(SplitDropOverlay));
        if (!Equals(z, _dropTarget))
        {
            _dropTarget = z;
            ShowDropPreview(z);
        }
        e.Effects = z != null ? DragDropEffects.Move : DragDropEffects.None;
    }

    private void SplitDrop_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (!e.Data.GetDataPresent(TabDragFormat)) return;
        _dropTarget = ZoneAt(e.GetPosition(SplitDropOverlay));
        _tabDropAccepted = _dropTarget != null;
    }

    private static bool IsPaneUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
         url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
         url.StartsWith("file:", StringComparison.OrdinalIgnoreCase));

    /// <summary>Loads a URL in split pane 2-4, or queues it if the pane's WebView2 is still starting.</summary>
    private void NavigatePane(int idx, string url)
    {
        var core = _paneViews[idx]?.CoreWebView2;
        if (core != null) core.Navigate(url);
        else _panePendingUrl[idx] = url;
    }

    private async Task ApplyTabDropAsync(BrowserTab tab, SplitDrop drop)
    {
        if (!_spaces.Any(s => s.Tabs.Contains(tab))) return;

        var before = _activeBeforeTabPress;
        _activeBeforeTabPress = null;
        if (before == tab) before = null;
        bool beforeIsTab = before != null && _spaces.Any(s => s.Tabs.Contains(before));
        bool beforeIsPin = before != null && _pins.Any(p => p.LiveTab == before);
        if (!beforeIsTab && !beforeIsPin) before = null;

        if (tab.IsPrivate)
        {
            ShowToast("Private tabs can't be moved into a split pane", null, "OK");
            return;
        }
        string url = tab.Url;
        if (!IsPaneUrl(url))
        {
            ShowToast("Open a page in this tab first, then drag it to split", null, "OK");
            return;
        }
        if (_current != null && _current.Tabs.Count <= 1 && _active == tab)
        {
            ShowToast("Open a second tab first: the split needs a page to stay in the main view", null, "OK");
            return;
        }

        int id = FreePaneId();
        if (id == 0) { ShowToast("Split view is full (4 pages)"); return; }

        // The dragged page goes in the half / quarter that was shown; the page you were on keeps the rest.
        int blank = 0;
        AddLeafBeside(drop.Target, drop.Side, drop.NewFirst, id);
        if (drop.Corner)
        {
            // quarter: the new side is cut again so the dragged page sits in the chosen corner; the other quarter stays empty
            blank = FreePaneId();
            if (blank != 0) AddLeafBeside(id, false, !drop.QuadTop, blank);
        }
        NavigatePane(id, url);
        ApplySplitLayout();
        _ = EnsurePaneAsync(id);
        if (blank != 0) _ = EnsurePaneAsync(blank);
        // The page that stays in the main view next to the split: the one you were on; if you dragged the page you were on, the page you used
        // just before it (a real page, not the blank tab that happens to sit next to it in the list). Chosen before the dragged tab is closed.
        var stay = before;
        if (stay == null && _current != null)
            stay = _current.Tabs.Where(t => t != tab)
                .OrderByDescending(t => IsPaneUrl(t.Url)).ThenByDescending(t => t.InactiveSince ?? DateTime.MinValue)
                .FirstOrDefault();
        await CloseTabAsync(tab);   // move, not copy: one page in memory
        if (stay != null && stay != _active && (_spaces.Any(s => s.Tabs.Contains(stay)) || _pins.Any(p => p.LiveTab == stay)))
            await ActivateTabAsync(stay);
        MarkSplitTab();
        ShowToast("Split view", () => DissolvePane(id, true));
    }
}

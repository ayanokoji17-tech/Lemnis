using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Lemnis;

// Drag a tab up / down (side list) or left / right (top bar) to put it in a new place. The same drag that opens a split
// when it is dropped on the page: dropped on the tab list instead, it just moves the tab. A thin line shows where it lands.
public partial class MainWindow
{
    private InsertLineAdorner? _insertLine;
    private ItemsControl? _insertLineOwner;

    private void WireTabReorder()
    {
        foreach (var list in new ListBox[] { TabList, TopTabList, IconTabList })
        {
            list.AllowDrop = true;
            list.DragEnter += TabList_DragOver;
            list.DragOver += TabList_DragOver;
            list.DragLeave += (s, e) => HideInsertLine();
            list.Drop += TabList_Drop;
        }
    }

    private bool IsHorizontalTabList(ItemsControl list) => ReferenceEquals(list, TopTabList);

    /// <summary>Where a tab dropped at this pointer position would go (0..Count = the gap before that index).</summary>
    private int InsertIndexAt(ItemsControl list, Point p, out Rect lineRect)
    {
        bool horizontal = IsHorizontalTabList(list);
        int count = list.Items.Count;
        lineRect = Rect.Empty;
        for (int i = 0; i < count; i++)
        {
            if (list.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c || c.ActualWidth <= 0) continue;
            Rect r = c.TransformToAncestor(list).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
            double mid = horizontal ? r.Left + r.Width / 2 : r.Top + r.Height / 2;
            double at = horizontal ? p.X : p.Y;
            if (at < mid)
            {
                lineRect = horizontal ? new Rect(r.Left - 1, r.Top, 2, r.Height) : new Rect(r.Left, r.Top - 1, r.Width, 2);
                return i;
            }
            if (i == count - 1)
                lineRect = horizontal ? new Rect(r.Right - 1, r.Top, 2, r.Height) : new Rect(r.Left, r.Bottom - 1, r.Width, 2);
        }
        return count;
    }

    private void TabList_DragOver(object sender, DragEventArgs e)
    {
        if (sender is not ItemsControl list || !e.Data.GetDataPresent(TabDragFormat)) return;
        var tab = e.Data.GetData(TabDragFormat) as BrowserTab;
        var payload = e.Data.GetDataPresent(TabDragWindowFormat) ? e.Data.GetData(TabDragWindowFormat) as TabDragPayload : null;
        bool crossWindow = payload != null && !ReferenceEquals(payload.SourceWindow, this);
        if (tab == null || _current == null || (!crossWindow && !_current.Tabs.Contains(tab)) || (crossWindow && tab.IsPrivate))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        InsertIndexAt(list, e.GetPosition(list), out var line);
        ShowInsertLine(list, line);
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    private void TabList_Drop(object sender, DragEventArgs e)
    {
        HideInsertLine();
        if (sender is not ItemsControl list || !e.Data.GetDataPresent(TabDragFormat)) return;
        if (e.Data.GetData(TabDragFormat) is not BrowserTab tab || _current == null) return;
        var payload = e.Data.GetDataPresent(TabDragWindowFormat) ? e.Data.GetData(TabDragWindowFormat) as TabDragPayload : null;
        int to = InsertIndexAt(list, e.GetPosition(list), out _);

        if (payload != null && !ReferenceEquals(payload.SourceWindow, this))
        {
            if (tab.IsPrivate) return;
            payload.SourceWindow._tabDropAccepted = true;
            e.Handled = true;
            _ = MergeTabFromWindowAsync(payload.SourceWindow, tab, to);
            return;
        }

        var tabs = _current.Tabs;
        int from = tabs.IndexOf(tab);
        if (from < 0) return;

        if (to > from) to--;                       // removing the tab first shifts everything after it up by one
        to = Math.Clamp(to, 0, tabs.Count - 1);
        e.Handled = true;
        if (to == from) return;

        tabs.Move(from, to);
        _ = ActivateTabAsync(tab);                // the tab you moved stays the one you are on
    }

    private async Task MergeTabFromWindowAsync(MainWindow sourceWindow, BrowserTab tab, int insertIndex)
    {
        if (_current == null) return;
        string url = tab.Url ?? "";
        var targetSpace = _current;
        await AddTabAsync(string.IsNullOrWhiteSpace(url) ? null : url, targetSpace.Name, true);
        if (targetSpace.Tabs.Count > 1)
        {
            int from = targetSpace.Tabs.Count - 1;
            int to = Math.Clamp(insertIndex, 0, targetSpace.Tabs.Count - 1);
            if (to != from) targetSpace.Tabs.Move(from, to);
        }
        Activate();
        await sourceWindow.RemoveTabAfterMoveOutAsync(tab);
    }

    // ---- press, hold and drag a tab up / down the list (left / right in the top bar): the tab follows the pointer, the others
    // make room, and it lands where you let go. Pulling the tab sideways out of the list hands over to the full drag
    // (split view, or "open in a new window"). Nothing is moved in the real list until you let go.
    private bool _reordering;
    private ItemsControl? _reorderList;
    private BrowserTab? _reorderTab;
    private FrameworkElement? _reorderDragged;
    private int _reorderFrom, _reorderTo;
    private double _reorderStartAlong, _reorderSpacing;
    private List<(double Pos, double Size)> _reorderSlots = new();
    private readonly Dictionary<FrameworkElement, Transform> _reorderSaved = new();

    private bool BeginReorder(ItemsControl list, BrowserTab tab, MouseEventArgs e)
    {
        try
        {
            int n = list.Items.Count;
            int from = list.Items.IndexOf(tab);
            if (from < 0 || n < 2) return false;
            bool horizontal = IsHorizontalTabList(list);
            var slots = new List<(double Pos, double Size)>();
            for (int i = 0; i < n; i++)
            {
                if (list.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c || c.ActualWidth <= 0 || c.ActualHeight <= 0) return false;
                Rect r = c.TransformToAncestor(list).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
                slots.Add(horizontal ? (r.Left, r.Width) : (r.Top, r.Height));
            }
            _reorderSlots = slots;
            _reorderSpacing = Math.Max(0, slots[1].Pos - slots[0].Pos - slots[0].Size);
            _reorderFrom = from;
            _reorderTo = from;
            _reorderList = list;
            _reorderTab = tab;
            Point p = e.GetPosition(list);
            _reorderStartAlong = horizontal ? p.X : p.Y;
            _reorderSaved.Clear();
            for (int i = 0; i < n; i++)
                if (list.ItemContainerGenerator.ContainerFromIndex(i) is FrameworkElement c) _reorderSaved[c] = c.RenderTransform;
            _reorderDragged = list.ItemContainerGenerator.ContainerFromIndex(from) as FrameworkElement;
            if (_reorderDragged != null) Panel.SetZIndex(_reorderDragged, 100);
            _reordering = true;
            list.CaptureMouse();
            return true;
        }
        catch
        {
            _reordering = false;
            _reorderSaved.Clear();
            return false;
        }
    }

    private void ContinueReorder(MouseEventArgs e)
    {
        var list = _reorderList;
        var tab = _reorderTab;
        if (list == null || tab == null) { EndReorder(false); return; }
        if (e.LeftButton != MouseButtonState.Pressed) { EndReorder(true); return; }
        try
        {
            bool horizontal = IsHorizontalTabList(list);
            Point p = e.GetPosition(list);
            double across = horizontal ? p.Y : p.X, acrossLen = horizontal ? list.ActualHeight : list.ActualWidth;
            if (across < -60 || across > acrossLen + 60)
            {
                // pulled well away from the list: it is no longer a reorder, it is the drag-out (split view / new window)
                EndReorder(false);
                if (!AnyOverlayOpen() && !_pageFullscreen) BeginTabDrag(list, tab);
                return;
            }
            var slots = _reorderSlots;
            int n = slots.Count, from = _reorderFrom;
            double minDelta = slots[0].Pos - slots[from].Pos;
            double maxDelta = slots[n - 1].Pos + slots[n - 1].Size - (slots[from].Pos + slots[from].Size);
            double delta = (horizontal ? p.X : p.Y) - _reorderStartAlong;
            delta = Math.Max(minDelta, Math.Min(maxDelta, delta));
            double center = slots[from].Pos + slots[from].Size / 2 + delta;
            int before = 0;
            for (int i = 0; i < n; i++)
                if (i != from && slots[i].Pos + slots[i].Size / 2 < center) before++;
            int to = before;
            _reorderTo = to;
            double step = slots[from].Size + _reorderSpacing;
            for (int i = 0; i < n; i++)
            {
                if (list.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c) continue;
                double shift = 0;
                if (i == from) shift = delta;
                else if (i < from && i >= to) shift = step;
                else if (i > from && i <= to) shift = -step;
                c.RenderTransform = horizontal ? new TranslateTransform(shift, 0) : new TranslateTransform(0, shift);
            }
        }
        catch
        {
            EndReorder(false);
        }
    }

    private void EndReorder(bool commit)
    {
        if (!_reordering) return;
        _reordering = false;
        var list = _reorderList;
        var tab = _reorderTab;
        int to = _reorderTo;
        foreach (var kv in _reorderSaved) { try { kv.Key.RenderTransform = kv.Value; } catch { } }
        _reorderSaved.Clear();
        if (_reorderDragged != null) { try { Panel.SetZIndex(_reorderDragged, 0); } catch { } }
        _reorderDragged = null;
        _reorderList = null;
        _reorderTab = null;
        try { list?.ReleaseMouseCapture(); } catch { }
        if (!commit || tab == null || _current == null) return;
        var tabs = _current.Tabs;
        int f = tabs.IndexOf(tab);
        if (f < 0) return;
        to = Math.Clamp(to, 0, tabs.Count - 1);
        if (to == f) return;
        tabs.Move(f, to);
        _ = ActivateTabAsync(tab);   // the tab you moved stays the one you are on
    }

    private void ShowInsertLine(ItemsControl list, Rect line)
    {
        if (line.IsEmpty) { HideInsertLine(); return; }
        if (_insertLine == null || !ReferenceEquals(_insertLineOwner, list))
        {
            HideInsertLine();
            var layer = AdornerLayer.GetAdornerLayer(list);
            if (layer == null) return;
            _insertLine = new InsertLineAdorner(list, FindResource("AccentBrush") as Brush ?? Brushes.DodgerBlue);
            _insertLineOwner = list;
            layer.Add(_insertLine);
        }
        _insertLine.Line = line;
    }

    private void HideInsertLine()
    {
        if (_insertLine != null && _insertLineOwner != null)
            AdornerLayer.GetAdornerLayer(_insertLineOwner)?.Remove(_insertLine);
        _insertLine = null;
        _insertLineOwner = null;
    }

    private sealed class InsertLineAdorner : Adorner
    {
        private readonly Brush _brush;
        private Rect _line;

        public InsertLineAdorner(UIElement adorned, Brush brush) : base(adorned)
        {
            _brush = brush;
            IsHitTestVisible = false;
        }

        public Rect Line
        {
            get => _line;
            set { _line = value; InvalidateVisual(); }
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (!_line.IsEmpty) dc.DrawRoundedRectangle(_brush, null, _line, 1, 1);
        }
    }
}

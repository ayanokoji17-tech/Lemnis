using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Lemnis;

// Split view, rewritten in 0.14.69 (the old 1/2/4-pane modes, "replaced page waits behind a half" stash and double-swipe were removed).
//
// Model: a layout TREE. Leaf 1 is always the active tab (PrimaryHost); leaves 2-4 are split pages (Pane2-4Frame, standalone
// WebViews). A branch cuts its box into A | B (Side = true: left | right) or A / B (Side = false: top / bottom) at Ratio.
// Dropping a tab on the page splits the leaf under the pointer: left / right / top / bottom half, or (page with at most 2
// panes) a corner quarter. Four panes from the start, no modes to pick.
//
// Placement is by hand (Width/Height/Margin inside WebArea, one grid cell), so nothing is ever re-parented (WebView2 HWNDs
// stay where they are). Dividers are thick WPF Borders in the gap between panes: drag to resize, double-click to centre.
// Dragging a divider until a side is (almost) gone dissolves it: that side's pages become normal tabs again.
public partial class MainWindow
{
    private sealed class SplitNode
    {
        public int Leaf;                  // 1..4 = leaf, 0 = branch
        public bool Side;                 // branch: true = A left | B right, false = A top / B bottom
        public double Ratio = 0.5;
        public SplitNode? A, B, Parent;
        public Rect Area;                 // leaf: where its page goes (set by ComputeSplitAreas)
        public Rect Box;                  // branch: whole box that it cuts
        public Border? Handle;            // branch: the thick divider
    }

    private SplitNode? _splitRoot;
    private const double DividerSize = 8;
    private const double SquashLimit = 0.06;

    // ---------------------------------------------------------------- tree helpers

    private static IEnumerable<SplitNode> SplitLeaves(SplitNode? n)
    {
        if (n is null) yield break;
        if (n.Leaf != 0) { yield return n; yield break; }
        foreach (var l in SplitLeaves(n.A)) yield return l;
        foreach (var l in SplitLeaves(n.B)) yield return l;
    }

    private static IEnumerable<SplitNode> SplitBranches(SplitNode? n)
    {
        if (n is null || n.Leaf != 0) yield break;
        yield return n;
        foreach (var b in SplitBranches(n.A)) yield return b;
        foreach (var b in SplitBranches(n.B)) yield return b;
    }

    private SplitNode? FindLeaf(int id) => SplitLeaves(_splitRoot).FirstOrDefault(l => l.Leaf == id);

    private int SplitLeafCount => _splitRoot is null ? 1 : SplitLeaves(_splitRoot).Count();

    private bool PaneVisible(int i) => i >= 2 && FindLeaf(i) != null;

    private int FreePaneId()
    {
        for (int i = 2; i <= 4; i++) if (FindLeaf(i) == null) return i;
        return 0;
    }

    private FrameworkElement ElementForLeaf(int id) => id switch
    {
        2 => Pane2Frame,
        3 => Pane3Frame,
        4 => Pane4Frame,
        _ => PrimaryHost,
    };

    private Panel PaneHostFor(int id) => id switch { 2 => Pane2Host, 3 => Pane3Host, _ => Pane4Host };

    private TextBox PaneUrlBoxFor(int id) => id switch { 2 => Pane2UrlBox, 3 => Pane3UrlBox, _ => Pane4UrlBox };

    private void ReplaceNode(SplitNode old, SplitNode with)
    {
        var parent = old.Parent;
        with.Parent = parent;
        if (parent is null) _splitRoot = with;
        else if (parent.A == old) parent.A = with;
        else parent.B = with;
    }

    /// <summary>Puts a new leaf next to an existing one: Side = left | right, otherwise top / bottom; newFirst = new page on the left / top.</summary>
    private void AddLeafBeside(int targetId, bool side, bool newFirst, int newId)
    {
        SplitNode? target;
        if (_splitRoot is null)
        {
            target = new SplitNode { Leaf = 1 };
            _splitRoot = target;
        }
        else target = FindLeaf(targetId);
        if (target is null) return;
        var fresh = new SplitNode { Leaf = newId };
        var branch = new SplitNode { Side = side, Ratio = 0.5 };
        ReplaceNode(target, branch);
        branch.A = newFirst ? fresh : target;
        branch.B = newFirst ? target : fresh;
        branch.A.Parent = branch;
        branch.B.Parent = branch;
    }

    private void RemoveLeafNode(SplitNode leaf)
    {
        var parent = leaf.Parent;
        if (parent is null) { _splitRoot = null; return; }
        var sibling = parent.A == leaf ? parent.B! : parent.A!;
        ReplaceNode(parent, sibling);
        if (parent.Handle != null) { WebArea.Children.Remove(parent.Handle); parent.Handle = null; }
        if (_splitRoot != null && _splitRoot.Leaf != 0) _splitRoot = null;   // a single page left = no split
    }

    // ---------------------------------------------------------------- layout

    private void ComputeSplitAreas(SplitNode n, Rect r)
    {
        if (n.Leaf != 0) { n.Area = r; return; }
        n.Box = r;
        double half = DividerSize / 2;
        if (n.Side)
        {
            double pos = r.Width * n.Ratio;
            double aw = Math.Max(1, pos - half), bx = pos + half;
            ComputeSplitAreas(n.A!, new Rect(r.X, r.Y, aw, r.Height));
            ComputeSplitAreas(n.B!, new Rect(r.X + bx, r.Y, Math.Max(1, r.Width - bx), r.Height));
        }
        else
        {
            double pos = r.Height * n.Ratio;
            double ah = Math.Max(1, pos - half), by = pos + half;
            ComputeSplitAreas(n.A!, new Rect(r.X, r.Y, r.Width, ah));
            ComputeSplitAreas(n.B!, new Rect(r.X, r.Y + by, r.Width, Math.Max(1, r.Height - by)));
        }
    }

    private void RelayoutSplit()
    {
        if (_splitRoot is null)
        {
            PrimaryHost.HorizontalAlignment = HorizontalAlignment.Stretch;
            PrimaryHost.VerticalAlignment = VerticalAlignment.Stretch;
            PrimaryHost.Width = double.NaN;
            PrimaryHost.Height = double.NaN;
            PrimaryHost.Margin = new Thickness(0);
            foreach (int i in new[] { 2, 3, 4 }) ElementForLeaf(i).Visibility = Visibility.Collapsed;
            return;
        }
        double w = WebArea.ActualWidth, h = WebArea.ActualHeight;
        if (w < 20 || h < 20) return;
        ComputeSplitAreas(_splitRoot, new Rect(0, 0, w, h));
        var live = new HashSet<int>();
        foreach (var leaf in SplitLeaves(_splitRoot))
        {
            live.Add(leaf.Leaf);
            var el = ElementForLeaf(leaf.Leaf);
            el.HorizontalAlignment = HorizontalAlignment.Left;
            el.VerticalAlignment = VerticalAlignment.Top;
            el.Margin = new Thickness(leaf.Area.X, leaf.Area.Y, 0, 0);
            el.Width = Math.Max(1, leaf.Area.Width);
            el.Height = Math.Max(1, leaf.Area.Height);
            el.Visibility = Visibility.Visible;
        }
        foreach (int i in new[] { 2, 3, 4 }) if (!live.Contains(i)) ElementForLeaf(i).Visibility = Visibility.Collapsed;

        foreach (var b in SplitBranches(_splitRoot))
        {
            b.Handle ??= MakeSplitHandle(b);
            if (!WebArea.Children.Contains(b.Handle)) WebArea.Children.Add(b.Handle);
            double half = DividerSize / 2;
            b.Handle.HorizontalAlignment = HorizontalAlignment.Left;
            b.Handle.VerticalAlignment = VerticalAlignment.Top;
            b.Handle.Cursor = b.Side ? Cursors.SizeWE : Cursors.SizeNS;
            if (b.Side)
            {
                b.Handle.Margin = new Thickness(b.Box.X + b.Box.Width * b.Ratio - half, b.Box.Y, 0, 0);
                b.Handle.Width = DividerSize; b.Handle.Height = b.Box.Height;
            }
            else
            {
                b.Handle.Margin = new Thickness(b.Box.X, b.Box.Y + b.Box.Height * b.Ratio - half, 0, 0);
                b.Handle.Width = b.Box.Width; b.Handle.Height = DividerSize;
            }
        }
    }

    /// <summary>The thick divider: the browser's theme gradient, lightly see-through (stronger on hover / while dragging).</summary>
    private Border MakeSplitHandle(SplitNode node)
    {
        var (gs, ge, angle, _) = BrowserGradientColors();
        var brush = new LinearGradientBrush(gs, ge, angle) { Opacity = 0.55 };
        var handle = new Border { Background = brush, CornerRadius = new CornerRadius(3), Tag = node, ToolTip = "Drag to resize · double-click to centre · drag to the edge to close this side" };
        handle.MouseEnter += (_, _) => brush.Opacity = 0.9;
        handle.MouseLeave += (_, _) => { if (_splitDragNode != node) brush.Opacity = 0.55; };
        handle.MouseLeftButtonDown += (s, e) =>
        {
            if (e.ClickCount == 2) { node.Ratio = 0.5; RelayoutSplit(); return; }
            _splitDragNode = node;
            handle.CaptureMouse();
            e.Handled = true;
        };
        handle.MouseMove += (s, e) =>
        {
            if (_splitDragNode != node || !handle.IsMouseCaptured) return;
            var p = e.GetPosition(WebArea);
            double r = node.Side ? (p.X - node.Box.X) / Math.Max(1, node.Box.Width) : (p.Y - node.Box.Y) / Math.Max(1, node.Box.Height);
            node.Ratio = Math.Clamp(r, 0.02, 0.98);
            RelayoutSplit();
        };
        handle.MouseLeftButtonUp += (s, e) =>
        {
            if (_splitDragNode != node) return;
            _splitDragNode = null;
            handle.ReleaseMouseCapture();
            brush.Opacity = 0.55;
            e.Handled = true;
            if (node.Ratio < SquashLimit) CollapseSubtree(node.A!);
            else if (node.Ratio > 1 - SquashLimit) CollapseSubtree(node.B!);
        };
        return handle;
    }

    private SplitNode? _splitDragNode;

    // ---------------------------------------------------------------- opening, closing, dissolving

    private void ApplySplitLayout()
    {
        RelayoutSplit();
        UpdateSplitUi();
    }

    private void UpdateSplitUi()
    {
        int n = SplitLeafCount;
        QuickSplitButton.Visibility = n > 1 ? Visibility.Visible : Visibility.Collapsed;
        SplitViewLabel.Text = SplitLabelText();
        MarkSplitTab();
    }

    /// <summary>The tab bar shows a "Split" mark on the tab that is in the split view (the page on the main side), with a tooltip naming the pages next to it.
    /// Called when the split changes and whenever another tab is activated (the panes stay, the main side is whichever tab is active).</summary>
    private void MarkSplitTab()
    {
        foreach (var t in _spaces.SelectMany(s => s.Tabs).Concat(AllPinnedSites().Select(p => p.LiveTab).OfType<BrowserTab>()))
            if (t != _active && t.IsInSplit) { t.IsInSplit = false; t.SplitHint = ""; }
        if (_active == null) return;
        if (_splitRoot is null) { _active.IsInSplit = false; _active.SplitHint = ""; return; }
        var others = SplitLeaves(_splitRoot).Select(l => l.Leaf).Where(i => i >= 2)
            .Select(i => UrlUtil.HostOf(PaneCurrentUrl(i))).Where(h => !string.IsNullOrEmpty(h)).ToList();
        _active.SplitHint = others.Count > 0 ? "Split view with " + string.Join(", ", others) : "Split view";
        _active.IsInSplit = true;
    }

    private string SplitLabelText() => SplitLeafCount > 1 ? $"Split: {SplitLeafCount} pages" : "Split: off";

    /// <summary>Close the whole split: every split page becomes an ordinary tab again (the page you are on stays).</summary>
    private void CycleSplit()
    {
        if (_splitRoot is null) { ShowToast("Drag a tab onto the page to split"); return; }
        DissolveSplit(0);
    }

    private string? PaneCurrentUrl(int id)
    {
        string? url = null;
        try { url = _paneViews[id]?.CoreWebView2?.Source; } catch { }
        if (string.IsNullOrEmpty(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) url = _panePendingUrl[id];
        return url;
    }

    private void DisposePaneView(int id)
    {
        var view = _paneViews[id];
        _paneViews[id] = null;
        _panePendingUrl[id] = null;
        try { PaneUrlBoxFor(id).Text = ""; } catch { }
        if (view is null) return;
        try { PaneHostFor(id).Children.Remove(view); } catch { }
        KillView(view);
    }

    /// <summary>A split page goes back to being a tab. Returns its address (null when it was an empty pane).</summary>
    private string? ReleasePane(int id, bool activateTab)
    {
        string? url = PaneCurrentUrl(id);
        var leaf = FindLeaf(id);
        if (leaf != null) RemoveLeafNode(leaf);
        DisposePaneView(id);
        if (IsPaneUrl(url)) _ = AddTabAsync(url, _current?.Name, activateTab);
        return url;
    }

    private void DissolvePane(int id, bool activateTab)
    {
        if (FindLeaf(id) == null) return;
        ReleasePane(id, activateTab);
        ApplySplitLayout();
    }

    /// <summary>
    /// Ends the split. Every split page becomes a normal tab; coverId = the pane that should be shown (its tab is activated),
    /// 0 = stay on the page you are on.
    /// </summary>
    private void DissolveSplit(int coverId)
    {
        var panes = SplitLeaves(_splitRoot).Select(l => l.Leaf).Where(i => i >= 2).ToList();
        _splitRoot = null;
        foreach (int id in panes) ReleasePane(id, id == coverId);
        foreach (var b in StaleSplitHandles()) WebArea.Children.Remove(b);
        ApplySplitLayout();
        ShowToast(panes.Count > 0 ? "Split closed: the pages are separate tabs again" : "Split closed");
    }

    private IEnumerable<Border> StaleSplitHandles() =>
        WebArea.Children.OfType<Border>().Where(b => b.Tag is SplitNode).ToList();

    /// <summary>A divider was dragged until one side is gone: close that side (its pages become tabs).</summary>
    private void CollapseSubtree(SplitNode squashed)
    {
        var gone = SplitLeaves(squashed).Select(l => l.Leaf).ToList();
        if (gone.Contains(1))
        {
            // the page you were on got squeezed out: the other side covers the window; show its first page
            var cover = SplitLeaves(_splitRoot).Select(l => l.Leaf).Where(i => i >= 2 && !gone.Contains(i)).FirstOrDefault();
            DissolveSplit(cover);
            return;
        }
        foreach (int id in gone)
        {
            var leaf = FindLeaf(id);
            if (leaf is null) continue;
            string? url = PaneCurrentUrl(id);
            RemoveLeafNode(leaf);
            DisposePaneView(id);
            if (IsPaneUrl(url)) _ = AddTabAsync(url, _current?.Name, false);
        }
        foreach (var b in StaleSplitHandles().Where(b => !SplitBranches(_splitRoot).Contains((SplitNode)b.Tag))) WebArea.Children.Remove(b);
        ApplySplitLayout();
        ShowToast("Split side closed: its page is a tab again");
    }

    /// <summary>"Open link in split view": a new page to the right of the one you are on.</summary>
    private void OpenLinkInSplit(string url)
    {
        int id = FreePaneId();
        if (id == 0) { ShowToast("Split view is full (4 pages)"); return; }
        AddLeafBeside(1, true, false, id);
        NavigatePane(id, url);
        ApplySplitLayout();
        _ = EnsurePaneAsync(id);
    }

    private void WireSplit()
    {
        WebArea.SizeChanged += (_, _) => RelayoutSplit();
        WirePaneButtons(2, Pane2BackBtn, Pane2ReloadBtn, Pane2CloseBtn);
        WirePaneButtons(3, Pane3BackBtn, Pane3ReloadBtn, Pane3CloseBtn);
        WirePaneButtons(4, Pane4BackBtn, Pane4ReloadBtn, Pane4CloseBtn);
    }

    private void WirePaneButtons(int id, Button back, Button reload, Button close)
    {
        back.Click += (_, _) => { var c = _paneViews[id]?.CoreWebView2; if (c != null && c.CanGoBack) c.GoBack(); };
        reload.Click += (_, _) => _paneViews[id]?.CoreWebView2?.Reload();
        close.Click += (_, _) => DissolvePane(id, false);
    }

    private async Task EnsurePaneAsync(int index)
    {
        if (_paneViews[index] != null) return;

        var host = PaneHostFor(index);
        var box = PaneUrlBoxFor(index);

        var view = new Microsoft.Web.WebView2.Wpf.WebView2();
        _paneViews[index] = view;
        host.Children.Add(view);
        try
        {
            var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? _settings.ActiveSpace);
            await view.EnsureCoreWebView2Async(env);
            var core = view.CoreWebView2;

            core.AddWebResourceRequestedFilter("*", Microsoft.Web.WebView2.Core.CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (s, e) => BlockIfAd(core, UrlUtil.HostOf(core.Source), e);
            core.SourceChanged += (s, e) => box.Text = core.Source;
            core.NewWindowRequested += (s, e) =>
            {
                if (IsLinkedPopupRequest(e))
                {
                    _ = OpenLinkedPopupAsync(e, _current?.Name ?? "Default", core, false);
                    return;
                }
                e.Handled = true;
                if (!string.IsNullOrEmpty(e.Uri)) core.Navigate(e.Uri);
            };
            core.WebMessageReceived += (s, e) => OnPaneWebMessage(index, e);
            try { core.Settings.IsSwipeNavigationEnabled = false; } catch { }
            await core.AddScriptToExecuteOnDocumentCreatedAsync(PaneSwipeScript);
            // a tab dragged into this pane wins; an empty pane stays blank instead of loading a search site
            string startUrl = _panePendingUrl[index] ?? "about:blank";
            _panePendingUrl[index] = null;
            core.Navigate(startUrl);
        }
        catch
        {
            // pane stays blank if WebView2 cannot start
        }
    }

    private void PaneUrl_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || sender is not TextBox tb) return;
        int idx = Convert.ToInt32(tb.Tag);
        string? url = UrlUtil.ResolveInput(tb.Text, _settings.DefaultSearchTemplate, _settings.SiteShortcuts, _settings.TryHttpsFirst);
        if (url is null || idx < 0 || idx >= _paneViews.Length) return;
        var core = _paneViews[idx]?.CoreWebView2;
        if (core != null) core.Navigate(url);
        e.Handled = true;
    }
}

using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Back / forward swipes inside split pages (0.14.69). The old "double swipe brings the replaced page back" is gone:
// one sideways swipe is simply back / forward, in the main page and in every split pane.
public partial class MainWindow
{
    // Page script of the split panes 2-4: sideways two-finger swipe = back / forward (the main page uses BootstrapScript).
    private const string PaneSwipeScript = """
(function () {
  if (window.__qbPaneBoot) return;
  window.__qbPaneBoot = true;
  function post(o) { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) {} }
  function field(t) {
    var tn = ((t && t.tagName) || '').toLowerCase();
    return tn === 'input' || tn === 'textarea' || tn === 'select' || !!(t && t.isContentEditable);
  }
  function canScroll(el, dx, dy) {
    for (var n = el; n && n.nodeType === 1; n = n.parentElement) {
      var cs = getComputedStyle(n);
      if (dx) {
        var ox = cs.overflowX;
        if ((ox === 'auto' || ox === 'scroll') && n.scrollWidth > n.clientWidth + 1) {
          if (dx < 0 && n.scrollLeft > 0) return true;
          if (dx > 0 && n.scrollLeft + n.clientWidth < n.scrollWidth - 1) return true;
        }
      }
      if (dy) {
        var oy = cs.overflowY;
        if ((oy === 'auto' || oy === 'scroll') && n.scrollHeight > n.clientHeight + 1) {
          if (dy < 0 && n.scrollTop > 0) return true;
          if (dy > 0 && n.scrollTop + n.clientHeight < n.scrollHeight - 1) return true;
        }
      }
    }
    var de = document.scrollingElement || document.documentElement;
    if (de) {
      var rootX = getComputedStyle(de).overflowX;
      var bodyX = document.body ? getComputedStyle(document.body).overflowX : '';
      var rootY = getComputedStyle(de).overflowY;
      var bodyY = document.body ? getComputedStyle(document.body).overflowY : '';
      if (dx && de.scrollWidth > de.clientWidth + 1) {
        if ((rootX === 'auto' || rootX === 'scroll' || bodyX === 'auto' || bodyX === 'scroll') &&
            ((dx < 0 && de.scrollLeft > 0) || (dx > 0 && de.scrollLeft + de.clientWidth < de.scrollWidth - 1))) return true;
      }
      if (dy && de.scrollHeight > de.clientHeight + 1 &&
          (rootY === 'auto' || rootY === 'scroll' || bodyY === 'auto' || bodyY === 'scroll')) {
        if (dy < 0 && de.scrollTop > 0) return true;
        if (dy > 0 && de.scrollTop + de.clientHeight < de.scrollHeight - 1) return true;
      }
    }
    return false;
  }
  var at = 0, blocked = false;
  document.addEventListener('wheel', function (e) {
    if (e.altKey || e.ctrlKey || e.shiftKey || e.metaKey) return;
    var now = Date.now();
    if (now - at > 250) blocked = Math.abs(e.deltaX) < Math.abs(e.deltaY) * 1.5;   // the first event of a gesture picks its axis
    at = now;
    if (blocked || Math.abs(e.deltaX) < 2 || Math.abs(e.deltaX) < Math.abs(e.deltaY) * 1.5) return;
    if (field(e.target) || canScroll(e.target, e.deltaX, 0)) { blocked = true; return; }
    post({ type: 'swipe', dx: e.deltaX });
  }, { passive: true, capture: true });
})();
""";


    private static int DirOf(JsonElement root) =>
        root.TryGetProperty("dir", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 1;

    private void HandleNavSwipe(int pane, int dir)
    {
        if (!_settings.SwipeNavigation) return;
        StepHistory(pane, dir);
    }

    /// <summary>Back (dir &lt; 0) or forward in the pane's page. Returns whether there was a step to take.</summary>
    private bool StepHistory(int pane, int dir)
    {
        if (pane == 1)
        {
            var c = _active?.View?.CoreWebView2;
            bool can = c != null && (dir < 0 ? c.CanGoBack : c.CanGoForward);
            if (dir < 0) GoBackActive(); else GoForwardActive();
            return can;
        }
        var pc = _paneViews[pane]?.CoreWebView2;
        if (pc == null) return false;
        if (dir < 0) { if (!pc.CanGoBack) return false; pc.GoBack(); return true; }
        if (!pc.CanGoForward) return false;
        pc.GoForward();
        return true;
    }

    /// <summary>Messages from the scripts inside split panes 2-4 (only swipes matter there).</summary>
    private void OnPaneWebMessage(int pane, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            string? json = e.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(json)) return;
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (Prop(root, "type") == "swipe") OnSwipeDelta(pane, SwipeDx(root));
            else if (Prop(root, "type") == "nav") HandleNavSwipe(pane, DirOf(root));
        }
        catch { /* a bad message from a page is ignored */ }
    }
}

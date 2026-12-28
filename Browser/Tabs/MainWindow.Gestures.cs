using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Mouse gestures (0.14.83, queue 5 item 58). Switch: Settings > Keyboard & Mouse > "Mouse gestures" (default OFF).
// Hold the RIGHT button, drag at least ~30 px, let go: Left = back, Right = forward, Down = new tab, Up = reload,
// Down then Right = close tab, Down then Left = reopen closed tab. A plain right-click still opens the normal menu; after a
// gesture the page's menu is suppressed. A page script (injected into pages opened after the switch is on; restart or reload
// to be sure) posts {type:'gesture', seq:'DR'} to OnWebMessage. Not available inside the sidebar or start page (they are WPF).
// UNVERIFIED on Windows: whether the right-button mouseup reaches the page before the context menu in every case.
public partial class MainWindow
{
    private const string GestureScript = """
(function () {
  if (window.__qbGest) return; window.__qbGest = true;
  var down = false, moved = false, pts = [], suppress = false;
  function dirOf(dx, dy) { return Math.abs(dx) > Math.abs(dy) ? (dx > 0 ? 'R' : 'L') : (dy > 0 ? 'D' : 'U'); }
  addEventListener('mousedown', function (e) { if (e.button === 2) { down = true; moved = false; pts = [[e.clientX, e.clientY]]; } }, true);
  addEventListener('mousemove', function (e) {
    if (!down) return;
    var l = pts[pts.length - 1], dx = e.clientX - l[0], dy = e.clientY - l[1];
    if (Math.abs(dx) + Math.abs(dy) >= 30) { pts.push([e.clientX, e.clientY]); moved = true; }
  }, true);
  addEventListener('mouseup', function (e) {
    if (e.button !== 2 || !down) return;
    down = false;
    if (!moved) return;
    var s = '';
    for (var i = 1; i < pts.length; i++) { var d = dirOf(pts[i][0] - pts[i - 1][0], pts[i][1] - pts[i - 1][1]); if (s.charAt(s.length - 1) !== d) s += d; }
    s = s.substring(0, 2);
    suppress = true; setTimeout(function () { suppress = false; }, 400);
    try { window.chrome.webview.postMessage(JSON.stringify({ type: 'gesture', seq: s })); } catch (x) {}
  }, true);
  addEventListener('contextmenu', function (e) { if (suppress) { e.preventDefault(); e.stopPropagation(); } }, true);
})();
""";

    private void WireGestures(CoreWebView2 core)
    {
        if (RunFlags.Bench || !_settings.MouseGestures) return;
        try { _ = core.AddScriptToExecuteOnDocumentCreatedAsync(GestureScript); } catch { }
    }

    private void HandleGesture(string seq)
    {
        if (!_settings.MouseGestures || AnyOverlayOpen()) return;
        switch (seq)
        {
            case "L": GoBackActive(); break;
            case "R": GoForwardActive(); break;
            case "D": HandleShortcut("t", false); break;
            case "U": ReloadActive(); break;
            case "DR": if (_active != null) _ = CloseTabAsync(_active); break;
            case "DL": _ = ReopenLastClosedTabAsync(); break;
        }
    }

    partial void AddMoreSettingsRowsLater18()
    {
        AddRow("Keyboard & Mouse", "gestures", "Mouse gestures", "\uE962", "\uE7C9",
            "Mouse gestures", "Hold the right button and drag: left = back, right = forward, down = new tab, up = reload, down then right = close tab, down then left = reopen tab. Applies to pages opened afterwards",
            SettingCheck(_settings.MouseGestures, v => _settings.MouseGestures = v),
            extraWords: "mouse gestures right button drag back forward close tab swipe stroke");
        AddMoreSettingsRowsLater20();
    }

    partial void AddMoreSettingsRowsLater20();
}

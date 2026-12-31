using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Find in page (Ctrl+F): a small borderless window at the top right of the page area, because a WPF
// control cannot draw over the WebView2 HWND (airspace). Highlights matches in the DOM so all hits are visible,
// shows "current / total", and supports Match case, Whole word and Highlight all.
public partial class MainWindow
{
    private Window? _findWin;
    private TextBox? _findBox;
    private TextBlock? _findCount;
    private CheckBox? _findCaseBox, _findWordBox, _findHighlightBox;
    private BrowserTab? _findHighlightTab;
    private string _findLastQuery = "";

    private const string FindClearJs = """
(function () {
  try {
    document.querySelectorAll('span.lemnis-find-hit').forEach(function (s) {
      s.replaceWith(document.createTextNode(s.textContent || ''));
    });
    if (document.body) document.body.normalize();
  } catch (e) {}
  window.__qbFindSpans = [];
  window.getSelection().removeAllRanges();
  return true;
})();
""";

    private void OpenFindBar()
    {
        if (_active?.View.CoreWebView2 == null || AnyOverlayOpen()) return;
        if (_findWin != null && _findBox != null)
        {
            _findWin.Activate();
            _findBox.Focus();
            _findBox.SelectAll();
            return;
        }

        var (bg, fg, card, subtle) = DialogColors();
        const double W = 430, H = 80;
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Owner = this,
            Width = W,
            Height = H,
            Background = bg,
            BorderBrush = subtle,
            BorderThickness = new Thickness(1),
            WindowStartupLocation = WindowStartupLocation.Manual,
        };

        try
        {
            var p = WebArea.PointToScreen(new Point(WebArea.ActualWidth, 0));
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget != null) p = src.CompositionTarget.TransformFromDevice.Transform(p);
            win.Left = Math.Max(0, p.X - W - 16);
            win.Top = p.Y + 8;
        }
        catch
        {
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        var rootPanel = new StackPanel { Margin = new Thickness(8, 6, 8, 6) };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var box = new TextBox
        {
            Padding = new Thickness(8, 4, 8, 4),
            Background = card,
            Foreground = fg,
            CaretBrush = fg,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        var count = new TextBlock { Foreground = subtle, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0), MinWidth = 64, TextAlignment = TextAlignment.Center };
        var prev = MakeDialogButton("\u2191");
        var next = MakeDialogButton("\u2193");
        var close = MakeDialogButton("\u2715");
        prev.ToolTip = "Previous (Shift+Enter)";
        next.ToolTip = "Next (Enter)";
        close.ToolTip = "Close (Esc)";
        prev.Margin = new Thickness(0, 0, 3, 0);
        next.Margin = new Thickness(0, 0, 3, 0);
        Grid.SetColumn(count, 1);
        Grid.SetColumn(prev, 2);
        Grid.SetColumn(next, 3);
        Grid.SetColumn(close, 4);
        row.Children.Add(box);
        row.Children.Add(count);
        row.Children.Add(prev);
        row.Children.Add(next);
        row.Children.Add(close);

        var optRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 6, 0, 0) };
        CheckBox Opt(string label, bool on, string tip)
        {
            var cb = new CheckBox { Content = label, IsChecked = on, Foreground = fg, FontSize = 11.5, Margin = new Thickness(0, 0, 12, 0), ToolTip = tip, VerticalContentAlignment = VerticalAlignment.Center };
            return cb;
        }
        var caseBox = Opt("Match case", _settings.FindMatchCase, "Case-sensitive search");
        var wordBox = Opt("Whole word", _settings.FindWholeWord, "Match whole words only");
        var hlBox = Opt("Highlight all", _settings.FindHighlightAll, "Highlight every match on the page");
        optRow.Children.Add(caseBox);
        optRow.Children.Add(wordBox);
        optRow.Children.Add(hlBox);
        rootPanel.Children.Add(row);
        rootPanel.Children.Add(optRow);
        win.Content = rootPanel;

        _findWin = win;
        _findBox = box;
        _findCount = count;
        _findCaseBox = caseBox;
        _findWordBox = wordBox;
        _findHighlightBox = hlBox;
        _findLastQuery = "";

        box.TextChanged += (_, _) => _ = FindInPageAsync(false, true);
        caseBox.Click += (_, _) => { _settings.FindMatchCase = caseBox.IsChecked == true; QueueSave(); _ = FindInPageAsync(false, true); };
        wordBox.Click += (_, _) => { _settings.FindWholeWord = wordBox.IsChecked == true; QueueSave(); _ = FindInPageAsync(false, true); };
        hlBox.Click += (_, _) => { _settings.FindHighlightAll = hlBox.IsChecked == true; QueueSave(); _ = FindInPageAsync(false, true); };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = FindInPageAsync((Keyboard.Modifiers & ModifierKeys.Shift) != 0, false);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                win.Close();
                e.Handled = true;
            }
        };
        prev.Click += (_, _) => _ = FindInPageAsync(true, false);
        next.Click += (_, _) => _ = FindInPageAsync(false, false);
        close.Click += (_, _) => win.Close();
        win.Closed += async (_, _) =>
        {
            _findWin = null;
            _findBox = null;
            _findCount = null;
            _findCaseBox = null;
            _findWordBox = null;
            _findHighlightBox = null;
            var t = _findHighlightTab ?? _active;
            _findHighlightTab = null;
            try
            {
                var core = t?.View.CoreWebView2;
                if (core != null) await core.ExecuteScriptAsync(FindClearJs);
            }
            catch { }
        };

        win.Show();
        _ = PrefillFindAsync(box);
        box.Focus();
    }

    private async Task PrefillFindAsync(TextBox box)
    {
        try
        {
            var core = _active?.View.CoreWebView2;
            if (core == null) return;
            string res = await core.ExecuteScriptAsync("String(window.getSelection ? window.getSelection().toString() : '')");
            string? sel = JsonSerializer.Deserialize<string>(res);
            if (!string.IsNullOrWhiteSpace(sel) && sel.Length <= 120 && box.Text.Length == 0)
            {
                box.Text = sel.Trim();
                box.SelectAll();
            }
        }
        catch { }
    }

    private async Task FindInPageAsync(bool backwards, bool fresh)
    {
        var tab = _active;
        var core = tab?.View.CoreWebView2;
        var box = _findBox;
        var label = _findCount;
        if (core == null || box == null || label == null) return;

        string q = box.Text;
        bool matchCase = _findCaseBox?.IsChecked == true;
        bool wholeWord = _findWordBox?.IsChecked == true;
        bool highlightAll = _findHighlightBox?.IsChecked != false;
        try
        {
            if (q.Length == 0)
            {
                await core.ExecuteScriptAsync(FindClearJs);
                label.Text = "";
                _findLastQuery = "";
                return;
            }
            // If the user switched tabs while the bar was open, clean up the old tab's highlights first.
            if (_findHighlightTab != null && _findHighlightTab != tab && _findHighlightTab.View?.CoreWebView2 is { } oldCore)
            {
                try { await oldCore.ExecuteScriptAsync(FindClearJs); } catch { }
            }
            bool rebuild = fresh || _findLastQuery != q || _findHighlightTab != tab;
            _findLastQuery = q;
            _findHighlightTab = tab;

            string js = """
(function(q, back, rebuild, matchCase, wholeWord, highlightAll) {
  try {
    function unwrap() {
      document.querySelectorAll('span.lemnis-find-hit').forEach(function (s) {
        s.replaceWith(document.createTextNode(s.textContent || ''));
      });
      if (document.body) document.body.normalize();
    }
    if (rebuild) {
      window.getSelection().removeAllRanges();
      unwrap();
      window.__qbFindSpans = [];
      window.__qbFindIdx = -1;
      if (!document.body) return { n: 0, cur: 0 };
      var walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT, {
        acceptNode: function (node) {
          if (!node.nodeValue || !node.nodeValue.trim()) return NodeFilter.FILTER_REJECT;
          var p = node.parentElement;
          if (p && p.closest('script,style,noscript,textarea,input,#qb-reader,.lemnis-find-hit')) return NodeFilter.FILTER_REJECT;
          return NodeFilter.FILTER_ACCEPT;
        }
      });
      var textNodes = [];
      while (walker.nextNode()) textNodes.push(walker.currentNode);
      var spans = [];
      var cap = 1500;
      var foundAny = false;
      for (var ni = 0; ni < textNodes.length; ni++) {
        var node = textNodes[ni];
        var text = node.nodeValue;
        var positions = [];
        var lowerText = matchCase ? text : text.toLowerCase();
        var needle = matchCase ? q : q.toLowerCase();
        var idx = 0;
        while ((idx = lowerText.indexOf(needle, idx)) !== -1) {
          var ok = true;
          if (wholeWord) {
            var before = idx > 0 ? lowerText.charAt(idx - 1) : ' ';
            var after = idx + needle.length < lowerText.length ? lowerText.charAt(idx + needle.length) : ' ';
            if (/[a-z0-9_]/.test(before) || /[a-z0-9_]/.test(after)) ok = false;
          }
          if (ok) positions.push(idx);
          idx += Math.max(1, needle.length);
        }
        if (positions.length === 0) continue;
        foundAny = true;
        if (!highlightAll || spans.length >= cap) continue;
        for (var pi = positions.length - 1; pi >= 0; pi--) {
          var start = positions[pi];
          if (spans.length >= cap) break;
          var mid = node.splitText(start);
          mid.splitText(q.length);
          var sp = document.createElement('span');
          sp.className = 'lemnis-find-hit';
          sp.style.cssText = 'background:#ffe14d;color:#111111;border-radius:2px;';
          sp.textContent = mid.textContent;
          mid.parentNode.replaceChild(sp, mid);
          spans.unshift(sp);
        }
      }
      window.__qbFindSpans = spans;
      window.__qbFindIdx = spans.length > 0 ? 0 : -1;
      if (!highlightAll && foundAny) {
        // Highlight-all turned off: navigate with window.find from top.
        window.find(q, !matchCase, false, true, false, true, false);
      }
    }
    var list = window.__qbFindSpans || [];
    var cur = -1;
    if (list.length > 0) {
      var prevIdx = typeof window.__qbFindIdx === 'number' ? window.__qbFindIdx : 0;
      cur = rebuild ? prevIdx : ((prevIdx + (back ? -1 : 1)) % list.length + list.length) % list.length;
      window.__qbFindIdx = cur;
      for (var i = 0; i < list.length; i++) {
        if (!list[i].isConnected) continue;
        list[i].style.cssText = i === cur
          ? 'background:#ff8c1a;color:#111111;border-radius:2px;outline:1px solid #c25a00;'
          : 'background:#ffe14d;color:#111111;border-radius:2px;';
      }
      if (list[cur] && list[cur].isConnected) {
        try { list[cur].scrollIntoView({ block: 'center', inline: 'nearest' }); } catch (e) { list[cur].scrollIntoView(); }
      }
    } else if (!highlightAll || !rebuild) {
      if (!rebuild) {
        var f = window.find(q, !matchCase, back, true, false, true, false);
        return { n: -1, cur: f ? 1 : 0 };
      }
      // Count matches for highlight-all mode without touching the DOM further when capped.
      var allText = document.body ? document.body.innerText : '';
      var hay = matchCase ? allText : allText.toLowerCase();
      var ndl = matchCase ? q : q.toLowerCase();
      var total = 0, pos = 0;
      while ((pos = hay.indexOf(ndl, pos)) !== -1 && total < 9999) {
        var ok2 = true;
        if (wholeWord) {
          var b = pos > 0 ? hay.charAt(pos - 1) : ' ';
          var a = pos + ndl.length < hay.length ? hay.charAt(pos + ndl.length) : ' ';
          if (/[a-z0-9_]/.test(b) || /[a-z0-9_]/.test(a)) ok2 = false;
        }
        if (ok2) total++;
        pos += Math.max(1, ndl.length);
      }
      return { n: total, cur: 0 };
    }
    if (list.length > 0) {
      var allT = document.body ? document.body.innerText : '';
      var h2 = matchCase ? allT : allT.toLowerCase();
      var n2 = matchCase ? q : q.toLowerCase();
      var total2 = 0, p2 = 0;
      while ((p2 = h2.indexOf(n2, p2)) !== -1 && total2 < 9999) {
        if (!wholeWord) total2++;
        else {
          var b2 = p2 > 0 ? h2.charAt(p2 - 1) : ' ';
          var a2 = p2 + n2.length < h2.length ? h2.charAt(p2 + n2.length) : ' ';
          if (!(/[a-z0-9_]/.test(b2) || /[a-z0-9_]/.test(a2))) total2++;
        }
        p2 += Math.max(1, n2.length);
      }
      return { n: total2, cur: cur + 1 };
    }
    return { n: 0, cur: 0 };
  } catch (e) { return { n: 0, cur: 0 }; }
})(
""" + JsonSerializer.Serialize(q) + "," +
                (backwards ? "true" : "false") + "," +
                (rebuild ? "true" : "false") + "," +
                (matchCase ? "true" : "false") + "," +
                (wholeWord ? "true" : "false") + "," +
                (highlightAll ? "true" : "false") + ")";
            string res = await core.ExecuteScriptAsync(js);
            if (string.IsNullOrEmpty(res) || res == "null") return;
            using var doc = JsonDocument.Parse(res);
            int n = doc.RootElement.TryGetProperty("n", out var nv) && nv.ValueKind == JsonValueKind.Number ? nv.GetInt32() : 0;
            int cur = doc.RootElement.TryGetProperty("cur", out var cv) && cv.ValueKind == JsonValueKind.Number ? cv.GetInt32() : 0;
            if (n == -1) label.Text = cur > 0 ? "Match" : "No match";
            else if (n == 0) label.Text = "No matches";
            else label.Text = (cur > 0 ? cur : 1) + " / " + n + (n >= 9999 ? "+" : "");
        }
        catch
        {
            // page may be navigating; searching again later works
        }
    }

    private void AddReaderAndFindSettingsRows()
    {
        AddRow("Browsing", "reader", "Reading & find", "\uE7BC", "\uE7BC",
            "Reader text size", "Default font size inside reading mode (13–34 px). You can also change it from the reader toolbar.",
            SettingCombo(new[] { "15", "17", "19", "21", "23", "26" },
                () => _settings.ReaderFontSize.ToString(),
                v => { if (int.TryParse(v, out int n)) _settings.ReaderFontSize = n; }),
            extraWords: "reader font size text reading mode");

        AddRow("Browsing", "reader", "Reading & find", "\uE7BC", "\uE8D2",
            "Reader theme", "Paper, White, Sepia or Dark background for reading mode",
            SettingCombo(new[] { "Paper", "White", "Sepia", "Dark" },
                () => _settings.ReaderTheme,
                v => _settings.ReaderTheme = v),
            extraWords: "reader theme dark sepia paper white background reading");

        AddRow("Browsing", "reader", "Reading & find", "\uE7BC", "\uE8A1",
            "Reader column width", "Width of the reading column in pixels",
            SettingCombo(new[] { "560", "680", "820", "1000" },
                () => _settings.ReaderWidth.ToString(),
                v => { if (int.TryParse(v, out int n)) _settings.ReaderWidth = n; }),
            extraWords: "reader width column narrow wide reading");

        AddRow("Browsing", "find", "Reading & find", "\uE721", "\uE721",
            "Find: match case by default", "Start the find bar with case-sensitive matching",
            SettingCheck(() => _settings.FindMatchCase, v => _settings.FindMatchCase = v),
            extraWords: "find match case search text");

        AddRow("Browsing", "find", "Reading & find", "\uE721", "\uE8A1",
            "Find: whole words only by default", "Match whole words rather than fragments inside words",
            SettingCheck(() => _settings.FindWholeWord, v => _settings.FindWholeWord = v),
            extraWords: "find whole word search text");

        AddRow("Browsing", "find", "Reading & find", "\uE721", "\uE790",
            "Find: highlight all matches", "Highlight every match on the page and step through them with Enter / Shift+Enter",
            SettingCheck(() => _settings.FindHighlightAll, v => _settings.FindHighlightAll = v),
            extraWords: "find highlight all matches search text");
    }
}

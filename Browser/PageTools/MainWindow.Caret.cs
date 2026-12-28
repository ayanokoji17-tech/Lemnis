using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Caret browsing + high contrast (0.14.71, queue item 45).
//  * Caret browsing: F7 (page menu "More tools", >caret, Settings > Appearance) turns the text cursor on for read-only
//    pages (move it with the arrow keys, select with Shift+arrows). It is an ENGINE switch (--enable-caret-browsing, added
//    in BuildBrowserArguments), so a change needs a restart. UNVERIFIED: whether WebView2 honours the switch.
//    F7 is caught in the window (WPF) and inside pages (script posts {type:'caret'} to OnWebMessage).
//  * High contrast: Settings > Appearance > "High contrast pages" (page menu, >contrast). Live, no restart: the DevTools
//    protocol Emulation.setEmulatedMedia forces forced-colors: active (+ prefers-contrast: more) so sites use the system
//    colour scheme. UNVERIFIED on Windows; applied to every tab when switched and to each page when it finishes loading.
public partial class MainWindow
{
    private const string CaretKeyScript = """
(function () {
  window.addEventListener('keydown', function (e) {
    if (e.key === 'F7' && !e.ctrlKey && !e.altKey && !e.shiftKey && !e.metaKey) {
      e.preventDefault();
      try { window.chrome.webview.postMessage(JSON.stringify({ type: 'caret' })); } catch (x) {}
    }
  }, true);
})();
""";

    private void WireCaret(CoreWebView2 core)
    {
        if (RunFlags.Bench) return;
        try { _ = core.AddScriptToExecuteOnDocumentCreatedAsync(CaretKeyScript); } catch { }
        core.NavigationCompleted += (s, e) => { if (_settings.HighContrastPages) _ = ApplyContrastAsync(core); };
        if (_settings.HighContrastPages) _ = ApplyContrastAsync(core);
    }

    private async Task ApplyContrastAsync(CoreWebView2 core)
    {
        try
        {
            string args = _settings.HighContrastPages
                ? "{\"features\":[{\"name\":\"forced-colors\",\"value\":\"active\"},{\"name\":\"prefers-contrast\",\"value\":\"more\"}]}"
                : "{\"features\":[{\"name\":\"forced-colors\",\"value\":\"\"},{\"name\":\"prefers-contrast\",\"value\":\"\"}]}";
            await core.CallDevToolsProtocolMethodAsync("Emulation.setEmulatedMedia", args);
        }
        catch { /* tab closed or protocol unavailable */ }
    }

    private void ApplyContrastToAllTabs()
    {
        foreach (var t in AllTabsForEngine())
            if (t.View.CoreWebView2 is { } c) _ = ApplyContrastAsync(c);
    }

    private void ToggleHighContrast()
    {
        _settings.HighContrastPages = !_settings.HighContrastPages;
        QueueSave();
        ApplyContrastToAllTabs();
        ShowToast(_settings.HighContrastPages ? "High contrast pages on" : "High contrast pages off");
    }

    private void ToggleCaretBrowsing()
    {
        _settings.CaretBrowsing = !_settings.CaretBrowsing;
        QueueSave();
        ShowToast(_settings.CaretBrowsing
            ? "Caret browsing on: restart the browser to apply"
            : "Caret browsing off: restart the browser to apply", null, "Undo", 6);
    }

    partial void AddMoreToolsExtra(MenuItem more, bool page)
    {
        var caret = new MenuItem { Header = _settings.CaretBrowsing ? "Caret browsing: turn off" : "Caret browsing: turn on", InputGestureText = "F7" };
        caret.Click += (_, _) => ToggleCaretBrowsing();
        var contrast = new MenuItem { Header = _settings.HighContrastPages ? "High contrast pages: turn off" : "High contrast pages: turn on" };
        contrast.Click += (_, _) => ToggleHighContrast();
        var reopenWin = new MenuItem { Header = "Reopen closed window", IsEnabled = _closedWindows.Count > 0 };
        reopenWin.Click += (_, _) => ReopenClosedWindow();
        more.Items.Add(reopenWin);
        more.Items.Add(caret);
        more.Items.Add(contrast);
    }

    partial void AddMoreSettingsRowsLater14()
    {
        AddRow("Appearance", "caret", "Caret browsing", "\uE8D2", "\uE8D2",
            "Caret browsing (F7)", "Move a text cursor through pages with the keyboard. Restart to apply",
            SettingCheck(_settings.CaretBrowsing, v => _settings.CaretBrowsing = v),
            extraWords: "caret browsing f7 text cursor keyboard accessibility select");
        AddRow("Appearance", "contrast", "High contrast", "\uE7F4", "\uE7F4",
            "High contrast pages", "Ask sites to use a strong high-contrast colour scheme. Takes effect at once",
            SettingCheck(_settings.HighContrastPages, v => { _settings.HighContrastPages = v; ApplyContrastToAllTabs(); }),
            extraWords: "high contrast forced colors accessibility dark light readable");
        AddMoreSettingsRowsLater15();
    }

    partial void AddMoreSettingsRowsLater15();
}

using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Global Privacy Control / Do Not Track (0.14.52). Switch: Settings > Privacy > "Send privacy signals" (default OFF).
// Top-level page requests (Document context only, so no cost on images/scripts) get the headers Sec-GPC: 1 and DNT: 1,
// and pages opened after the switch is on see navigator.globalPrivacyControl = true and navigator.doNotTrack = "1".
// Limits: sub-resource requests do not carry the headers; the JS values apply to tabs created after the switch was turned
// on (restart to be sure). Skipped in bench mode.
public partial class MainWindow
{
    private const string PrivacySignalScript = """
(function () {
  try { Object.defineProperty(Navigator.prototype, 'globalPrivacyControl', { get: function () { return true; }, configurable: true }); } catch (e) {}
  try { Object.defineProperty(Navigator.prototype, 'doNotTrack', { get: function () { return '1'; }, configurable: true }); } catch (e) {}
})();
""";

    private void WirePrivacySignals(CoreWebView2 core)
    {
        if (RunFlags.Bench) return;
        try
        {
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Document);
            core.WebResourceRequested += (s, e) =>
            {
                if (!_settings.SendPrivacySignals || e.ResourceContext != CoreWebView2WebResourceContext.Document) return;
                try
                {
                    e.Request.Headers.SetHeader("Sec-GPC", "1");
                    e.Request.Headers.SetHeader("DNT", "1");
                }
                catch { /* request not editable */ }
            };
            if (_settings.SendPrivacySignals) _ = core.AddScriptToExecuteOnDocumentCreatedAsync(PrivacySignalScript);
        }
        catch { /* older runtime */ }
    }

    partial void AddMoreSettingsRowsLater4()
    {
        AddRow("Privacy", "gpc", "Privacy signals", "\uE72E", "\uE72E",
            "Send privacy signals", "Tells sites not to sell or track you (Global Privacy Control and Do Not Track). Sites may ignore it. Fully applies to tabs opened after switching it on",
            SettingCheck(_settings.SendPrivacySignals, v => _settings.SendPrivacySignals = v),
            extraWords: "gpc global privacy control do not track dnt sec-gpc tracking signal");
        AddMoreSettingsRowsLater5();
    }

    partial void AddMoreSettingsRowsLater5();
}

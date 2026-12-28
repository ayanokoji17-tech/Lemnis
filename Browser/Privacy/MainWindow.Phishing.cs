using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Phishing / malware protection switch (0.14.73, queue item 47). WebView2 has a real setting for it:
// CoreWebView2Settings.IsReputationCheckingRequired (Microsoft Defender SmartScreen: warns before dangerous sites and
// downloads; the address is checked against Microsoft's reputation service, which is why privacy-minded users may want it
// off). Default ON, as in the engine. Settings > Privacy > "Phishing and malware protection", >safebrowsing / >smartscreen.
// Live for all open tabs, no restart. Chromium's own Google Safe Browsing is not used by WebView2 and has no switch here.
public partial class MainWindow
{
    private void ApplyPhishingProtection(CoreWebView2 core)
    {
        if (RunFlags.Bench) return;
        try { core.Settings.IsReputationCheckingRequired = _settings.PhishingProtection; }
        catch { /* older runtime */ }
    }

    private void ApplyPhishingProtectionToAllTabs()
    {
        foreach (var t in AllTabsForEngine())
            if (t.View.CoreWebView2 is { } c) ApplyPhishingProtection(c);
    }

    partial void AddMoreSettingsRowsLater16()
    {
        AddRow("Privacy", "phishing", "Phishing protection", "\uE72E", "\uE83D",
            "Phishing and malware protection", "Warns before opening dangerous sites and downloads using Microsoft Defender SmartScreen. Turning it off stops sending addresses to Microsoft's reputation service. Takes effect at once",
            SettingCheck(_settings.PhishingProtection, v => { _settings.PhishingProtection = v; ApplyPhishingProtectionToAllTabs(); }),
            extraWords: "phishing malware safe browsing smartscreen defender reputation warning dangerous sites");
        AddMoreSettingsRowsLater17();
    }

    partial void AddMoreSettingsRowsLater17();
}

using System.Text.RegularExpressions;

namespace Lemnis;

// Preferred languages for websites (0.14.57). Settings > Browsing > Links > "Website languages": a comma list in order of
// preference, e.g. "en-US, hi, fr". Restart to apply. It sets the engine's Accept-Language through --accept-lang=<list>
// and CoreWebView2EnvironmentOptions.Language (first entry; also the page language the engine reports). Empty = the
// Windows language, as before. UNVERIFIED that the WebView2 runtime honours --accept-lang; check with
// https://httpbin.org/headers (see "Accept-Language") or navigator.languages in DevTools.
public partial class MainWindow
{
    private static readonly Regex LangTag = new(@"^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$", RegexOptions.Compiled);

    /// <summary>The cleaned language list from settings (valid BCP 47-looking tags only, max 6).</summary>
    private List<string> PreferredLanguages() =>
        (_settings.WebsiteLanguages ?? "").Split(',', ';', ' ')
            .Select(x => x.Trim()).Where(x => LangTag.IsMatch(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();

    partial void AddMoreSettingsRowsLater8()
    {
        AddRow("Browsing", "languages", "Languages", "\uE774", "\uE774",
            "Website languages", "Languages websites should use, best first, e.g. en-US, hi, fr. Empty = your Windows language. Restart to apply",
            SettingText(_settings.WebsiteLanguages, v => _settings.WebsiteLanguages = v, 200),
            extraWords: "language languages accept-language locale website preferred english hindi translate");
        AddMoreSettingsRowsLater9();
    }

    partial void AddMoreSettingsRowsLater9();
}

using System.Text.RegularExpressions;

namespace Lemnis;

// Proxy settings inside the browser (0.14.58). Settings > Privacy > Proxy: "Use Windows settings" (default, as before),
// "No proxy" (--no-proxy-server) or "Manual" with an address such as 127.0.0.1:8080, http://proxy.example:3128 or
// socks5://127.0.0.1:1080, plus an optional bypass list ("localhost;*.example.com"). Engine switch: restart to apply.
// A proxy that asks for a user name and password uses the same sign-in dialog as websites (MainWindow.BasicAuth.cs),
// which should be shown for proxy 407 challenges too (UNVERIFIED). Invalid addresses are ignored (plain Windows settings).
public partial class MainWindow
{
    private static readonly string[] ProxyChoices = { "Use Windows settings", "No proxy", "Manual" };
    private static readonly Regex ProxyAddress = new(@"^((https?|socks[45]h?)://)?[A-Za-z0-9.\-]+(:\d{1,5})?$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Command-line switches for the chosen proxy mode (empty list = leave the engine alone).</summary>
    private List<string> ProxySwitches()
    {
        var list = new List<string>();
        if (_settings.ProxyMode == "No proxy") list.Add("--no-proxy-server");
        else if (_settings.ProxyMode == "Manual")
        {
            string addr = (_settings.ProxyAddress ?? "").Trim();
            if (!ProxyAddress.IsMatch(addr)) return list;
            list.Add("--proxy-server=" + addr);
            string bypass = Regex.Replace(_settings.ProxyBypass ?? "", @"[^A-Za-z0-9.*;,:\-\[\]<>]", "").Trim();
            if (bypass.Length > 0) list.Add("--proxy-bypass-list=" + bypass.Replace(',', ';'));
        }
        return list;
    }

    partial void AddMoreSettingsRowsLater9()
    {
        AddRow("Privacy", "proxy", "Proxy", "\uE774", "\uE774",
            "Proxy", "Use Windows settings, no proxy, or your own proxy server. Restart to apply",
            SettingCombo(ProxyChoices, _settings.ProxyMode, v => _settings.ProxyMode = v),
            extraWords: "proxy server socks http vpn network connection tor");
        AddRow("Privacy", "proxy", "Proxy", "\uE774", "\uE774",
            "Proxy address", "Used when Proxy is Manual, e.g. 127.0.0.1:8080 or socks5://127.0.0.1:1080",
            SettingText(_settings.ProxyAddress, v => _settings.ProxyAddress = v),
            extraWords: "proxy address host port socks5");
        AddRow("Privacy", "proxy", "Proxy", "\uE774", "\uE774",
            "Proxy bypass list", "Sites that skip the proxy, separated by semicolons, e.g. localhost;*.example.com",
            SettingText(_settings.ProxyBypass, v => _settings.ProxyBypass = v),
            advanced: true, extraWords: "proxy bypass exceptions no proxy for");
        AddMoreSettingsRowsLater10();
    }

    partial void AddMoreSettingsRowsLater10();
}

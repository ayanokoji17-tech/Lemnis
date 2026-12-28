namespace Lemnis;

// Secure DNS / DNS over HTTPS (0.14.44): Settings > Privacy > Secure DNS. Off = the normal Windows DNS.
// UNVERIFIED: WebView2 exposes no DoH API in SDK 1.0.2957.106, so this uses the Chromium feature switch
// --enable-features=DnsOverHttps:Templates/<escaped url>/Fallback/true (merged into the one --enable-features list
// in BuildBrowserArguments). If lookups on Windows still go to plain DNS (check with https://1.1.1.1/help for
// Cloudflare), the runtime ignores the switch; then the only fix is Windows' own DoH setting.
public partial class MainWindow
{
    private static readonly string[] SecureDnsChoices = { "Off", "Cloudflare", "Google", "Quad9", "Custom" };

    private string? SecureDnsTemplate()
    {
        return _settings.SecureDnsProvider switch
        {
            "Cloudflare" => "https://chrome.cloudflare-dns.com/dns-query",
            "Google" => "https://dns.google/dns-query{?dns}",
            "Quad9" => "https://dns.quad9.net/dns-query",
            "Custom" => _settings.SecureDnsCustomUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? _settings.SecureDnsCustomUrl.Trim() : null,
            _ => null,
        };
    }

    /// <summary>Feature entry for --enable-features, or null when Secure DNS is off.</summary>
    private string? SecureDnsFeature()
    {
        string? t = SecureDnsTemplate();
        return t is null ? null : "DnsOverHttps:Templates/" + Uri.EscapeDataString(t) + "/Fallback/true";
    }
}

using System.Net;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// HTTPS-only mode (0.14.38, Settings > Browsing > Links). When on, a top-level navigation to a plain http:// site is
// cancelled and a warning window asks: Try HTTPS (default) / Continue to the site / Cancel. "Continue" allows that host
// until the browser closes. Local and intranet addresses (localhost, 127.x, 10.x, 192.168.x, 172.16-31.x, *.local,
// single-word hosts) are never blocked. The warning is a C# window, not an in-page interstitial: loading HTML into the
// tab would change its address to about:blank, which the start-page logic treats as a new tab.
public partial class MainWindow
{
    private readonly HashSet<string> _httpAllowedHosts = new(StringComparer.OrdinalIgnoreCase);

    private void WireHttpsOnly(CoreWebView2 core)
    {
        core.NavigationStarting += (s, e) =>
        {
            if (!_settings.HttpsOnly) return;
            string url = e.Uri ?? "";
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return;
            string host = UrlUtil.HostOf(url);
            if (host.Length == 0 || IsLocalHost(host) || _httpAllowedHosts.Contains(host)) return;
            e.Cancel = true;
            Dispatcher.BeginInvoke(new Action(() => AskHttpSite(core, url, host)));
        };
    }

    private static bool IsLocalHost(string host)
    {
        if (host == "localhost" || host.EndsWith(".local") || host.EndsWith(".localhost") || !host.Contains('.')) return true;
        if (IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return true;
            var b = ip.GetAddressBytes();
            if (b.Length == 4)
                return b[0] == 10 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 169 && b[1] == 254);
            return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal;
        }
        return false;
    }

    private void AskHttpSite(CoreWebView2 core, string url, string host)
    {
        var (bg, fg, _, subtle) = DialogColors();
        var head = new TextBlock { Text = "⚠ " + host + " is not secure", Foreground = fg, FontSize = 15,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        var note = new TextBlock { Text = "HTTPS-only mode is on. This address uses plain http://, so others on the network could " +
            "read or change what you send and see. Try the secure version first.", Foreground = subtle, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12) };
        var tryHttps = MakeDialogButton("Try HTTPS");
        tryHttps.IsDefault = true;
        var cont = MakeDialogButton("Continue to site");
        var cancel = MakeDialogButton("Cancel");
        cancel.IsCancel = true;
        cont.Margin = new Thickness(0, 6, 0, 0);
        cancel.Margin = new Thickness(0, 6, 0, 0);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(head);
        panel.Children.Add(note);
        panel.Children.Add(tryHttps);
        panel.Children.Add(cont);
        panel.Children.Add(cancel);
        var win = new Window { Title = "Not secure", Owner = this, Content = panel, Background = bg, Width = 380,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        string choice = "";
        tryHttps.Click += (_, _) => { choice = "https"; win.Close(); };
        cont.Click += (_, _) => { choice = "http"; win.Close(); };
        win.ShowDialog();
        try
        {
            if (choice == "https") core.Navigate("https://" + url.Substring("http://".Length));
            else if (choice == "http") { _httpAllowedHosts.Add(host); core.Navigate(url); }
        }
        catch { }
    }
}

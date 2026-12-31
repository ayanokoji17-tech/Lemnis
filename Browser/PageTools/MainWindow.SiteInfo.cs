using System.Net.Http;
using System.Security.Cryptography.X509Certificates;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Security indicator + site info (0.14.6).
// A small icon button after the top Back/Forward/Reload arrows shows the connection state of the active page:
//   lock = https, warning "Not secure" = http, red warning = the page had a certificate error, page icon = local file, hidden = start page.
// Clicking it (or ">site") opens a small popup with the host, connection state, certificate (fetched on demand with a
// separate HEAD request, so pages pay nothing), this site's permissions (Allow / Block / Ask) and its cookies (count + delete).
public partial class MainWindow
{
    private Button? _siteInfoButton;
    private Window? _siteInfoPopup;
    private static readonly FontFamily SiteIconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private enum SiteSecurity { None, Secure, NotSecure, CertError, File }

    private void BuildSiteInfoButton()
    {
        _siteInfoButton = new Button
        {
            FontFamily = SiteIconFont,
            FontSize = 12,
            Padding = new Thickness(6, 2, 6, 2),
            Visibility = Visibility.Collapsed,
            Cursor = Cursors.Hand,
            Focusable = false,
        };
        if (TryFindResource("GhostButton") is Style st) _siteInfoButton.Style = st;
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_siteInfoButton, true);
        _siteInfoButton.Click += (_, _) => ShowSiteInfo();
        TopNavArrows.Children.Add(_siteInfoButton);
    }

    private void PlaceSiteInfoButton(bool horizontal)
    {
        if (_siteInfoButton is null) return;
        Panel target = horizontal ? HorizontalAddressActions : TopNavArrows;
        if (ReferenceEquals(_siteInfoButton.Parent, target)) return;
        (_siteInfoButton.Parent as Panel)?.Children.Remove(_siteInfoButton);
        if (horizontal) target.Children.Insert(0, _siteInfoButton);
        else target.Children.Add(_siteInfoButton);
    }

    private SiteSecurity SecurityOf(BrowserTab? tab)
    {
        string? url = tab?.Url;
        if (tab is null || string.IsNullOrEmpty(url) || IsStartPageUrl(url)) return SiteSecurity.None;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return SiteSecurity.None;
        if (u.Scheme == Uri.UriSchemeFile) return SiteSecurity.File;
        if (u.Scheme == Uri.UriSchemeHttp) return SiteSecurity.NotSecure;
        if (u.Scheme != Uri.UriSchemeHttps) return SiteSecurity.None;
        if (!string.IsNullOrEmpty(tab.CertErrorHost) && string.Equals(tab.CertErrorHost, u.Host, StringComparison.OrdinalIgnoreCase))
            return SiteSecurity.CertError;
        return SiteSecurity.Secure;
    }

    /// <summary>Called from SetAddressText, i.e. whenever the active tab or its address changes.</summary>
    private void UpdateSiteInfoButton()
    {
        if (_siteInfoButton is null) return;
        UpdateStar();
        var sec = SecurityOf(_active);
        _siteInfoButton.ClearValue(Control.ForegroundProperty);
        switch (sec)
        {
            case SiteSecurity.Secure:
                _siteInfoButton.Content = "\uE72E";   // lock
                _siteInfoButton.ToolTip = "Connection is secure · site info";
                break;
            case SiteSecurity.NotSecure:
                _siteInfoButton.Content = MakeIconLabel("\uE7BA", "Not secure");
                _siteInfoButton.ToolTip = "Not secure: this page does not use HTTPS · site info";
                break;
            case SiteSecurity.CertError:
                _siteInfoButton.Content = MakeIconLabel("\uE7BA", "Not secure");
                _siteInfoButton.Foreground = new SolidColorBrush(Color.FromRgb(0xD9, 0x3A, 0x2F));
                _siteInfoButton.ToolTip = "Certificate error on this site · site info";
                break;
            case SiteSecurity.File:
                _siteInfoButton.Content = "\uE8A5";   // document
                _siteInfoButton.ToolTip = "Local file";
                break;
        }
        _siteInfoButton.Visibility = sec == SiteSecurity.None ? Visibility.Collapsed : Visibility.Visible;
    }

    private static StackPanel MakeIconLabel(string glyph, string text)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock { Text = glyph, FontFamily = SiteIconFont, VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = " " + text, FontFamily = SystemFonts.MessageFontFamily, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
        return sp;
    }

    /// <summary>Hosts the user explicitly chose to proceed to despite a certificate error. In-memory only: cleared when Lemnis exits.</summary>
    private static readonly HashSet<string> SessionCertBypassHosts = new(StringComparer.OrdinalIgnoreCase);

    private void WireSiteSecurity(BrowserTab tab, CoreWebView2 core)
    {
        core.ServerCertificateErrorDetected += (s, e) =>
        {
            try
            {
                string host = Uri.TryCreate(e.RequestUri, UriKind.Absolute, out var u) ? u.Host : "";
                if (host.Length > 0 && SessionCertBypassHosts.Contains(host))
                {
                    e.Action = CoreWebView2ServerCertificateErrorAction.AlwaysAllow;
                    tab.CertErrorHost = null;
                    tab.CertErrorStatus = null;
                    if (tab == _active) UpdateSiteInfoButton();
                    return;
                }
            }
            catch { }
            // Otherwise WebView2's own error page stays (default action); we only remember it for the indicator.
            try
            {
                if (Uri.TryCreate(e.RequestUri, UriKind.Absolute, out var u)) tab.CertErrorHost = u.Host;
                tab.CertErrorStatus = e.ErrorStatus.ToString();
                if (tab == _active) UpdateSiteInfoButton();
            }
            catch { }
        };
        core.NavigationStarting += (s, e) =>
        {
            // a new host starts clean; the same host keeps its warning
            if (tab.CertErrorHost is null) return;
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) ||
                !string.Equals(u.Host, tab.CertErrorHost, StringComparison.OrdinalIgnoreCase))
            {
                tab.CertErrorHost = null;
                tab.CertErrorStatus = null;
            }
        };
    }

    private static string OriginOf(Uri u) => u.IsDefaultPort ? $"{u.Scheme}://{u.Host}" : $"{u.Scheme}://{u.Host}:{u.Port}";

    private void ShowSiteInfo()
    {
        try { _siteInfoPopup?.Close(); } catch { }
        var tab = _active;
        var core = tab?.View.CoreWebView2;
        if (tab is null || core is null || !Uri.TryCreate(tab.Url, UriKind.Absolute, out var uri))
        {
            ShowToast("No site open in this tab");
            return;
        }
        var sec = SecurityOf(tab);
        var (bg, fg, card, subtle) = DialogColors();

        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            SizeToContent = SizeToContent.Height,
            Width = 340,
            ShowInTaskbar = false,
            Owner = this,
            Background = bg,
            Foreground = fg,
            FontFamily = FontFamily,
            BorderBrush = subtle,
            BorderThickness = new Thickness(1),
        };
        _siteInfoPopup = win;
        win.Deactivated += (_, _) => { try { win.Close(); } catch { } };
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };

        var root = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
        win.Content = root;

        root.Children.Add(new TextBlock { Text = uri.Host.Length > 0 ? uri.Host : uri.LocalPath, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        string status = sec switch
        {
            SiteSecurity.Secure => "Connection is secure. Information you send to this site is encrypted.",
            SiteSecurity.NotSecure => "Not secure. This site does not use HTTPS, so others on the network can see or change what you send. Don't enter passwords or card details.",
            SiteSecurity.CertError => "Certificate error (" + (tab.CertErrorStatus ?? "unknown") + "). The site's identity could not be verified. Someone may be impersonating it.",
            SiteSecurity.File => "This is a file on your computer.",
            _ => "",
        };
        root.Children.Add(new TextBlock { Text = status, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Foreground = sec is SiteSecurity.CertError ? new SolidColorBrush(Color.FromRgb(0xD9, 0x3A, 0x2F)) : fg });

        // certificate, fetched on demand
        if (uri.Scheme == Uri.UriSchemeHttps)
        {
            root.Children.Add(SectionHeader("Certificate", subtle));
            var certText = new TextBlock { Text = "Checking…", TextWrapping = TextWrapping.Wrap, Foreground = subtle, FontSize = 11.5 };
            root.Children.Add(certText);
            _ = FillCertificateAsync(uri, certText);
        }

        if (sec == SiteSecurity.CertError || tab.CertErrorHost != null || SessionCertBypassHosts.Contains(uri.Host))
        {
            var certRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            if (!SessionCertBypassHosts.Contains(uri.Host))
            {
                var allowBtn = MakeDialogButton("Continue anyway (this session)");
                allowBtn.ToolTip = "Bypass the certificate warning for " + uri.Host + " until Lemnis closes. Only do this on a site you trust (e.g. a local router or dev server).";
                allowBtn.Click += (_, _) =>
                {
                    SessionCertBypassHosts.Add(uri.Host);
                    win.Close();
                    try { core.Reload(); } catch { }
                    ShowToast("Certificate warning bypassed for " + uri.Host + " until Lemnis closes");
                };
                certRow.Children.Add(allowBtn);
            }
            if (SessionCertBypassHosts.Count > 0)
            {
                var resetBtn = MakeDialogButton("Reset session exceptions");
                resetBtn.Margin = new Thickness(6, 0, 0, 0);
                resetBtn.Click += async (_, _) =>
                {
                    SessionCertBypassHosts.Clear();
                    try { await core.ClearServerCertificateErrorActionsAsync(); } catch { }
                    win.Close();
                    try { core.Reload(); } catch { }
                    ShowToast("Session certificate exceptions cleared");
                };
                certRow.Children.Add(resetBtn);
            }
            root.Children.Add(certRow);
        }

        // permissions for this origin
        if (uri.Scheme is "http" or "https")
        {
            root.Children.Add(SectionHeader("Permissions", subtle));
            var permPanel = new StackPanel();
            permPanel.Children.Add(new TextBlock { Text = "Loading…", Foreground = subtle, FontSize = 11.5 });
            root.Children.Add(permPanel);
            _ = FillSitePermissionsAsync(core, OriginOf(uri), permPanel, subtle);

            root.Children.Add(SectionHeader("Cookies", subtle));
            var cookieRow = new DockPanel();
            var cookieText = new TextBlock { Text = "Counting…", VerticalAlignment = VerticalAlignment.Center, FontSize = 11.5 };
            var delBtn = MakeDialogButton("Delete");
            delBtn.IsEnabled = false;
            DockPanel.SetDock(delBtn, Dock.Right);
            cookieRow.Children.Add(delBtn);
            cookieRow.Children.Add(cookieText);
            root.Children.Add(cookieRow);
            _ = FillCookiesAsync(core, uri, cookieText, delBtn);
        }

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        var copy = MakeDialogButton("Copy address");
        copy.Click += (_, _) => { try { Clipboard.SetText(tab.Url); } catch { } win.Close(); ShowToast("Address copied"); };
        var close = MakeDialogButton("Close");
        close.Margin = new Thickness(6, 0, 0, 0);
        close.Click += (_, _) => win.Close();
        buttons.Children.Add(copy);
        buttons.Children.Add(close);
        root.Children.Add(buttons);

        PositionPopupUnder(win, _siteInfoButton?.IsVisible == true ? _siteInfoButton : null);
        win.Show();
        win.Activate();
    }

    private void AddSecuritySessionRows()
    {
        AddRow("Privacy", "cert", "Security", "\uEA18", "\uE72E",
            "Session certificate exceptions", "Reset any 'continue anyway' choices made on certificate-error pages since Lemnis started (never saved to disk)",
            MakeCertResetButton(), extraWords: "certificate ssl tls https bypass self signed reset exception security");
    }

    private Button MakeCertResetButton()
    {
        var b = MakeDialogButton("Clear");
        b.Click += async (_, _) =>
        {
            SessionCertBypassHosts.Clear();
            foreach (var w in AllWindows.ToList())
                foreach (var t in w.AllTabsForEngine())
                    if (t.View?.CoreWebView2 is { } c)
                        try { await c.ClearServerCertificateErrorActionsAsync(); } catch { }
            ShowToast("Session certificate exceptions cleared");
        };
        return b;
    }

    private static TextBlock SectionHeader(string text, Brush subtle) => new()
    {
        Text = text.ToUpperInvariant(),
        FontSize = 10.5,
        FontWeight = FontWeights.SemiBold,
        Foreground = subtle,
        Margin = new Thickness(0, 12, 0, 4),
    };

    /// <summary>Places a popup window under an element (or near the top-left of the main window). Handles DPI.</summary>
    private void PositionPopupUnder(Window win, FrameworkElement? anchor)
    {
        try
        {
            if (anchor != null)
            {
                var src = PresentationSource.FromVisual(anchor);
                var px = anchor.PointToScreen(new Point(0, anchor.ActualHeight + 4));
                var dip = src?.CompositionTarget?.TransformFromDevice.Transform(px) ?? px;
                win.Left = dip.X;
                win.Top = dip.Y;
                win.WindowStartupLocation = WindowStartupLocation.Manual;
                return;
            }
        }
        catch { }
        win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
    }

    private static async Task FillCertificateAsync(Uri uri, TextBlock target)
    {
        X509Certificate2? cert = null;
        string? policyErrors = null;
        try
        {
            using var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback = (_, c, _, errors) =>
                {
                    if (c != null) cert = new X509Certificate2(c);
                    if (errors != System.Net.Security.SslPolicyErrors.None) policyErrors = errors.ToString();
                    return true;   // we only read it; the page itself is protected by WebView2
                },
                AllowAutoRedirect = false,
                UseCookies = false,
            };
            using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(8) };
            using var req = new HttpRequestMessage(HttpMethod.Head, new Uri(OriginOf(uri) + "/"));
            using var _ = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
        }
        catch
        {
            // HEAD refused / timeout: the handshake may still have given us the certificate
        }

        if (cert is null)
        {
            target.Text = "Could not read the certificate.";
            return;
        }
        string subject = cert.GetNameInfo(X509NameType.SimpleName, false);
        string issuer = cert.GetNameInfo(X509NameType.SimpleName, true);
        string issuerOrg = "";
        foreach (var part in cert.Issuer.Split(','))
        {
            var p = part.Trim();
            if (p.StartsWith("O=", StringComparison.OrdinalIgnoreCase)) { issuerOrg = p.Substring(2).Trim('"'); break; }
        }
        var text = $"Issued to: {subject}\nIssued by: {issuer}{(issuerOrg.Length > 0 && issuerOrg != issuer ? " (" + issuerOrg + ")" : "")}\nValid: {cert.NotBefore:d} to {cert.NotAfter:d}";
        if (policyErrors != null) text += "\nProblem: " + policyErrors;
        target.Text = text;
    }

    private static string PermissionName(CoreWebView2PermissionKind k) => k switch
    {
        CoreWebView2PermissionKind.Microphone => "Microphone",
        CoreWebView2PermissionKind.Camera => "Camera",
        CoreWebView2PermissionKind.Geolocation => "Location",
        CoreWebView2PermissionKind.Notifications => "Notifications",
        CoreWebView2PermissionKind.OtherSensors => "Motion sensors",
        CoreWebView2PermissionKind.ClipboardRead => "Clipboard",
        CoreWebView2PermissionKind.MultipleAutomaticDownloads => "Automatic downloads",
        CoreWebView2PermissionKind.FileReadWrite => "File editing",
        CoreWebView2PermissionKind.Autoplay => "Autoplay",
        CoreWebView2PermissionKind.LocalFonts => "Local fonts",
        CoreWebView2PermissionKind.MidiSystemExclusiveMessages => "MIDI devices",
        CoreWebView2PermissionKind.WindowManagement => "Window management",
        _ => k.ToString(),
    };

    private static readonly CoreWebView2PermissionKind[] CommonPermissions =
    {
        CoreWebView2PermissionKind.Camera,
        CoreWebView2PermissionKind.Microphone,
        CoreWebView2PermissionKind.Geolocation,
        CoreWebView2PermissionKind.Notifications,
    };

    private async Task FillSitePermissionsAsync(CoreWebView2 core, string origin, StackPanel panel, Brush subtle)
    {
        var states = new Dictionary<CoreWebView2PermissionKind, CoreWebView2PermissionState>();
        try
        {
            var all = await core.Profile.GetNonDefaultPermissionSettingsAsync();
            foreach (var p in all)
                if (string.Equals(p.PermissionOrigin.TrimEnd('/'), origin, StringComparison.OrdinalIgnoreCase))
                    states[p.PermissionKind] = p.PermissionState;
        }
        catch { }

        panel.Children.Clear();
        var kinds = CommonPermissions.Concat(states.Keys).Distinct().ToList();
        foreach (var kind in kinds)
        {
            var row = new DockPanel { Margin = new Thickness(0, 2, 0, 2) };
            var combo = new ComboBox { Width = 92, FontSize = 11.5 };
            combo.Items.Add("Ask");
            combo.Items.Add("Allow");
            combo.Items.Add("Block");
            var cur = states.TryGetValue(kind, out var st) ? st : CoreWebView2PermissionState.Default;
            combo.SelectedIndex = cur switch { CoreWebView2PermissionState.Allow => 1, CoreWebView2PermissionState.Deny => 2, _ => 0 };
            var k = kind;
            combo.SelectionChanged += async (_, _) =>
            {
                var ns = combo.SelectedIndex switch { 1 => CoreWebView2PermissionState.Allow, 2 => CoreWebView2PermissionState.Deny, _ => CoreWebView2PermissionState.Default };
                try { await core.Profile.SetPermissionStateAsync(k, origin, ns); }
                catch { ShowToast("Could not change this permission"); }
            };
            DockPanel.SetDock(combo, Dock.Right);
            row.Children.Add(combo);
            row.Children.Add(new TextBlock { Text = PermissionName(kind), VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
            panel.Children.Add(row);
        }
        panel.Children.Add(new TextBlock { Text = "Changes apply the next time the site asks. Reload the page if it is already using one.", Foreground = subtle, FontSize = 10.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
    }

    private async Task FillCookiesAsync(CoreWebView2 core, Uri uri, TextBlock text, Button del)
    {
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync(OriginOf(uri));
            int n = cookies.Count;
            text.Text = n == 0 ? "No cookies from this site" : n == 1 ? "1 cookie from this site" : $"{n} cookies from this site";
            del.IsEnabled = n > 0;
            del.Click += async (_, _) =>
            {
                try
                {
                    foreach (var c in cookies) core.CookieManager.DeleteCookie(c);
                    del.IsEnabled = false;
                    // 0.14.88: also clear local storage, IndexedDB, cache storage and service workers of this origin
                    string origin = OriginOf(uri);
                    try
                    {
                        await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin",
                            System.Text.Json.JsonSerializer.Serialize(new { origin = origin.TrimEnd('/'), storageTypes = "all" }));
                    }
                    catch { /* cookies are gone anyway */ }
                    text.Text = "Cookies and site data deleted. Reload to sign out of the site";
                }
                catch { ShowToast("Could not delete the cookies"); }
            };
        }
        catch
        {
            text.Text = "Could not read cookies";
        }
    }
}

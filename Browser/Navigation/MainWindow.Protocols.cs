using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Links that open another app (mailto:, tel:, zoom...), with "always allow for this site" (0.14.13).
public partial class MainWindow
{
    private bool _protocolPromptOpen;

    private void WireProtocols(BrowserTab tab, CoreWebView2 core)
    {
        core.LaunchingExternalUriScheme += (_, e) =>
        {
            e.Cancel = true;   // we ask and launch ourselves
            if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)) return;
            string scheme = uri.Scheme.ToLowerInvariant();
            if (scheme is "file" or "javascript" or "data" or "ms-msdt" or "search-ms" or "ms-officecmd") return;
            string uriText = e.Uri, origin = e.InitiatingOrigin ?? "", key = origin + "|" + scheme;
            bool canRemember = !tab.IsPrivate && origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            if (canRemember && e.IsUserInitiated && _settings.AllowedProtocolSites.Contains(key)) { LaunchUri(uriText); return; }
            if (_protocolPromptOpen) return;
            _protocolPromptOpen = true;
            // Not inside the event handler: a modal window there would re-enter WebView2.
            Dispatcher.BeginInvoke(() => AskProtocol(uriText, scheme, origin, key, canRemember));
        };
    }

    private void AskProtocol(string uri, string scheme, string origin, string key, bool canRemember)
    {
        var (bg, fg, _, _) = DialogColors();
        var panel = new StackPanel { Margin = new Thickness(18) };
        panel.Children.Add(new TextBlock
        {
            Text = (origin.Length > 0 ? origin : "This page") + " wants to open an app for \"" + scheme + "\" links.",
            Foreground = fg, TextWrapping = TextWrapping.Wrap,
        });
        var always = new CheckBox { Content = "Always allow for this site", Foreground = fg, Margin = new Thickness(0, 10, 0, 10) };
        if (canRemember) panel.Children.Add(always);
        var open = MakeDialogButton("Open app");
        var cancel = MakeDialogButton("Cancel");
        cancel.IsCancel = true;
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        row.Children.Add(cancel);
        row.Children.Add(open);
        panel.Children.Add(row);
        var win = new Window
        {
            Title = "Open another app?", Owner = this, Content = panel, Background = bg, Width = 380,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
        };
        open.Click += (_, _) =>
        {
            if (canRemember && always.IsChecked == true) { _settings.AllowedProtocolSites.Add(key); QueueSave(); }
            win.Close();
            LaunchUri(uri);
        };
        try { win.ShowDialog(); }
        finally { _protocolPromptOpen = false; }
    }

    private void LaunchUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch { ShowToast("No app is set up to open this link"); }
    }
}

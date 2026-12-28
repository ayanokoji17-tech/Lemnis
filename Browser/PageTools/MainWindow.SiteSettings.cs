using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Per-site settings page + text-only mode (0.14.98 and 0.14.99, queue 7 items 76 and 81).
// Page menu "Site settings…" and >sitesettings: one window for the current site with "Run JavaScript" and "Load images"
// switches (stored per host in BrowserSettings.SiteRules), a button to the existing permissions/cookies popup (Site info) and
// "Forget this site's rules". JavaScript is switched in NavigationStarting (CoreWebView2Settings.IsScriptEnabled, so it takes
// effect on the next load: the window offers Reload). Images are blocked through a WebResourceRequested filter on the Image
// context (added only when something needs it); a blocked image gets an empty 403 answer. Global "Text-only mode"
// (Settings > Tabs, >textonly) blocks images everywhere, handy on slow connections and for low RAM. Images that are inline
// data: URLs or CSS backgrounds loaded as images are covered by the same filter. UNVERIFIED on Windows.
public class SiteRule
{
    public bool JsOff { get; set; }
    public bool ImagesOff { get; set; }
}

public partial class MainWindow
{
    // weak keys: a strong set kept every closed or unloaded page (and its tab) alive for the whole session
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, object> _imageFilterCores = new();

    private SiteRule? RuleFor(string host)
    {
        if (host.Length == 0) return null;
        return _settings.SiteRules.TryGetValue(host.ToLowerInvariant(), out var r) ? r : null;
    }

    private bool ImagesBlockedFor(string host) => _settings.BlockImages || RuleFor(host)?.ImagesOff == true;

    private void WireSiteRules(CoreWebView2 core)
    {
        core.NavigationStarting += (s, e) =>
        {
            try
            {
                if (!e.IsRedirected) core.Settings.IsScriptEnabled = RuleFor(UrlUtil.HostOf(e.Uri))?.JsOff != true;
                if (!_imageFilterCores.TryGetValue(core, out _) && ImagesBlockedFor(UrlUtil.HostOf(e.Uri))) EnsureImageFilter(core);
            }
            catch { }
        };
        core.WebResourceRequested += (s, e) =>
        {
            if (e.ResourceContext != CoreWebView2WebResourceContext.Image) return;
            try
            {
                if (!ImagesBlockedFor(UrlUtil.HostOf(core.Source))) return;
                e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
            }
            catch { }
        };
        if (_settings.BlockImages) EnsureImageFilter(core);
    }

    private void EnsureImageFilter(CoreWebView2 core)
    {
        if (RunFlags.Bench || _imageFilterCores.TryGetValue(core, out _)) return;
        try { core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.Image); _imageFilterCores.AddOrUpdate(core, true); } catch { }
    }

    private void ToggleTextOnly()
    {
        _settings.BlockImages = !_settings.BlockImages;
        QueueSave();
        if (_settings.BlockImages)
            foreach (var t in AllTabsForEngine()) if (t.View.CoreWebView2 is { } c) EnsureImageFilter(c);
        ShowToast(_settings.BlockImages ? "Text-only mode on. Reload pages to drop their images" : "Text-only mode off. Reload pages to get images back");
    }

    private void OpenSiteSettings()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (_active == null || host.Length == 0 || IsStartPageUrl(_active.Url)) { ShowToast("Open a web page first"); return; }
        string key = host.ToLowerInvariant();
        var rule = RuleFor(key) ?? new SiteRule();

        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = "Site settings", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Background = bg,
        };
        var col = new StackPanel { Margin = new Thickness(18), MinWidth = 340 };
        col.Children.Add(new TextBlock { Text = host, Foreground = fg, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 2) });
        col.Children.Add(new TextBlock { Text = "Rules for this site only", Foreground = subtle, Margin = new Thickness(0, 0, 0, 12) });

        var js = new CheckBox { Content = "Run JavaScript", IsChecked = !rule.JsOff, Foreground = fg, Margin = new Thickness(0, 0, 0, 6) };
        var img = new CheckBox { Content = "Load images", IsChecked = !rule.ImagesOff, Foreground = fg, Margin = new Thickness(0, 0, 0, 6) };
        col.Children.Add(js);
        col.Children.Add(img);
        col.Children.Add(new TextBlock { Text = _settings.BlockImages ? "Text-only mode is on, so images stay blocked everywhere." : "Changes apply after a reload.",
            Foreground = subtle, FontSize = 11.5, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap, MaxWidth = 340 });

        var perm = MakeDialogButton("Permissions and cookies…");
        perm.HorizontalAlignment = HorizontalAlignment.Left;
        perm.Margin = new Thickness(0, 0, 0, 14);
        perm.Click += (_, _) => { win.Close(); Dispatcher.BeginInvoke(new Action(ShowSiteInfo)); };
        col.Children.Add(perm);

        var save = MakeDialogButton("Save and reload");
        var forget = MakeDialogButton("Forget rules");
        var cancel = MakeDialogButton("Cancel");
        save.IsDefault = true; cancel.IsCancel = true;
        forget.Margin = new Thickness(8, 0, 0, 0); cancel.Margin = new Thickness(8, 0, 0, 0);
        void Apply(bool forgetAll)
        {
            if (forgetAll || (js.IsChecked == true && img.IsChecked == true)) _settings.SiteRules.Remove(key);
            else _settings.SiteRules[key] = new SiteRule { JsOff = js.IsChecked != true, ImagesOff = img.IsChecked != true };
            QueueSave();
            if (_active?.View.CoreWebView2 is { } c)
            {
                if (_settings.SiteRules.TryGetValue(key, out var r) && r.ImagesOff) EnsureImageFilter(c);
                try { c.Reload(); } catch { }
            }
            win.Close();
        }
        save.Click += (_, _) => Apply(false);
        forget.Click += (_, _) => Apply(true);
        cancel.Click += (_, _) => win.Close();
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        row.Children.Add(save); row.Children.Add(forget); row.Children.Add(cancel);
        col.Children.Add(row);
        win.Content = col;
        win.ShowDialog();
    }
}

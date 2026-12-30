using System.Windows.Media.Imaging;
using System.IO;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

public partial class MainWindow
{
    // ---------------------------------------------------------------- navigation

    private async Task NavigateActiveAsync(string text)
    {
        if (await TryHandleAddressCommandAsync(text)) return;
        string? url = UrlUtil.ResolveInput(text, _settings.DefaultSearchTemplate, _settings.SiteShortcuts, _settings.TryHttpsFirst);
        if (url is null) return;
        CloseOverlays();

        if (_active is null)
        {
            await AddTabAsync(url);
            return;
        }

        var core = _active.View.CoreWebView2;
        if (core != null)
        {
            core.Navigate(url);
        }
        else
        {
            _active.Url = url;
            await EnsureTabInitAsync(_active);
        }
    }

    private async Task NewTabAsync()
    {
        CloseOverlays();
        // Ctrl+T / the + button ALWAYS opens one more tab, even when the current tab is already a blank new tab.
        await AddTabAsync(null);   // AddTabAsync shows the start page
    }

    private async Task OpenFromBarAsync(string text)
    {
        if (await TryHandleAddressCommandAsync(text)) return;
        string? url = UrlUtil.ResolveInput(text, _settings.DefaultSearchTemplate, _settings.SiteShortcuts, _settings.TryHttpsFirst);
        if (url == null) return;   // nothing typed: stay on the new tab page (closing it first left a black, empty page)
        CloseOverlays();
        if (_active != null && string.IsNullOrEmpty(_active.Url) && _current != null && _current.Tabs.Contains(_active))
            await NavigateActiveAsync(text);
        else
            await AddTabAsync(url);
    }

    private void FocusLater(UIElement element)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            element.Focus();
            Keyboard.Focus(element);
        }), DispatcherPriority.Input);
    }
}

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
    // ---------------------------------------------------------------- tabs

    public async Task<BrowserTab> AddTabAsync(string? url, string? spaceName = null, bool activate = true, bool isPrivate = false)
    {
        var space = _spaces.FirstOrDefault(s => s.Name == spaceName) ?? _current ?? _spaces[0];
        bool blank = string.IsNullOrWhiteSpace(url);
        string target = blank ? (!isPrivate && UseHomeForNewTabs ? HomeTargetUrl : "") : url!;
        var tab = new BrowserTab(target, space.Name, isPrivate);
        space.Tabs.Add(tab);

        if (activate && space == _current)
        {
            await ActivateTabAsync(tab);
            if (blank && string.IsNullOrEmpty(target) && _ready) ShowStartPage();
        }

        QueueSave();
        return tab;
    }

    private async Task ActivateTabAsync(BrowserTab tab)
    {
        if (_pageFullscreen && tab != _active) SetPageFullscreen(false);
        var previous = _active;
        if (previous != null && previous != tab)
        {
            await CaptureTabThumbnailSafeAsync(previous, 90);
            if (!ReferenceEquals(_active, previous)) return;   // another switch already took over during capture
        }
        foreach (var sp in _spaces)
        {
            foreach (var t in sp.Tabs)
            {
                if (t != tab && t.View.Visibility == Visibility.Visible)
                {
                    t.View.Visibility = Visibility.Collapsed;
                    t.InactiveSince = DateTime.UtcNow;
                    SetMemoryLevel(t, true);
                }
            }
        }
        foreach (var pin in AllPinnedSites())
        {
            if (pin.LiveTab != null && pin.LiveTab != tab && pin.LiveTab.View.Visibility == Visibility.Visible)
            {
                pin.LiveTab.View.Visibility = Visibility.Collapsed;
                pin.LiveTab.InactiveSince = DateTime.UtcNow;
                SetMemoryLevel(pin.LiveTab, true);
            }
            pin.IsActive = pin.LiveTab == tab;
        }
        if (_settings.AutoFloatVideo && previous != null && previous != tab && previous.IsPlayingAudio)
            _ = FloatVideoInTabAsync(previous, forceEnter: true);   // leaving a playing video: float it
        if (_settings.AutoFloatVideo && previous != tab)
            _ = ReturnFloatingVideoAsync(tab);                     // coming back to a tab whose video is floating: put it back in the page

        _active = tab;
        MarkSplitTab();   // tab bar: the split mark follows the active tab (MainWindow.Split.cs)
        if (tab.GroupHidden) SetGroupCollapsed(tab, false);   // never hide the tab you are looking at
        UpdateMediaControllerUi();   // Keep the sidebar media cards in sync with the active tab
        bool inCurrentSpace = _current != null && _current.Tabs.Contains(tab);
        if (_current != null && inCurrentSpace)
            _current.ActiveIndex = Math.Max(0, _current.Tabs.IndexOf(tab));

        _syncingSelection = true;
        var listSel = inCurrentSpace ? tab : null;
        TabList.SelectedItem = listSel;
        TopTabList.SelectedItem = listSel;
        IconTabList.SelectedItem = listSel;
        _syncingSelection = false;

        if (!PrimaryHost.Children.Contains(tab.View)) PrimaryHost.Children.Add(tab.View);
        tab.View.Visibility = Visibility.Visible;
        tab.InactiveSince = null;

        // the start page belongs to blank tabs only; "Home" mode gives a blank non-private tab its Home URL
        if (_ready)
        {
            if (string.IsNullOrEmpty(tab.Url) && !tab.IsPrivate && UseHomeForNewTabs)
            {
                tab.Url = HomeTargetUrl;
                try { tab.View.CoreWebView2?.Navigate(HomeTargetUrl); } catch { }
                CloseOverlays();
            }
            else if (string.IsNullOrEmpty(tab.Url)) ShowStartPage();
            else CloseOverlays();
        }

        SetAddressText(tab.Url);
        TitleText.Text = string.IsNullOrWhiteSpace(tab.Title) ? "Lemnis" : tab.Title;
        UpdateToolbarState();
        UpdateNavButtons();
        UpdateLoadingIndicator();

        await EnsureTabInitAsync(tab);
        SetMemoryLevel(tab, false);
        if (tab.Discarded)
        {
            // page was unloaded and has just been recreated: nothing to resume
            tab.Discarded = false;
            tab.Suspended = false;
        }

        if (tab.Suspended && tab.View.CoreWebView2 != null)
        {
            tab.View.CoreWebView2.Resume();
            tab.Suspended = false;
        }
        ReloadIfCrashed(tab);   // renderer died while the tab was in the background
        if (_active == tab)
        {
            _ = ApplySiteStylesAsync(tab);
            ApplySavedZoom(tab);
            UpdateNavButtons();
        }
        QueueSave();
    }

    private void SetAddressText(string? url)
    {
        string text = url ?? "";
        AddressBox.Text = text;
        CompactAddressBox.Text = text;
        HorizontalAddressBox.Text = text;
        if (_topAddressBox != null && !_topAddressBox.IsKeyboardFocused) _topAddressBox.Text = text;
        UpdateSiteInfoButton();
    }

    private void UpdateNavButtons()
    {
        var core = _active?.View.CoreWebView2;
        bool back = core != null && core.CanGoBack;
        bool fwd = core != null && core.CanGoForward;
        bool hasPage = core != null;

        if (_active != null)
        {
            _active.CanGoBack = back;
            _active.CanGoForward = fwd;
        }

        BackButton.IsEnabled = back;
        ForwardButton.IsEnabled = fwd;
        ReloadButton.IsEnabled = hasPage;
        HorizontalBackButton.IsEnabled = back;
        HorizontalForwardButton.IsEnabled = fwd;
        HorizontalReloadButton.IsEnabled = hasPage;
        IconBackBtn.IsEnabled = back;
        IconForwardBtn.IsEnabled = fwd;
        IconReloadBtn.IsEnabled = hasPage;
        if (_topBackBtn != null) _topBackBtn.IsEnabled = back;
        if (_topForwardBtn != null) _topForwardBtn.IsEnabled = fwd;
        if (_topReloadBtn != null) _topReloadBtn.IsEnabled = hasPage;
    }

    private void UpdateLoadingIndicator()
    {
        var visibility = _active?.IsLoading == true ? Visibility.Visible : Visibility.Collapsed;
        LoadingBar.Visibility = visibility;
        HorizontalLoadingBar.Visibility = visibility;
    }

    private async Task EnsureTabInitAsync(BrowserTab tab)
    {
        if (tab.View.CoreWebView2 != null) { tab.MarkReady(); return; }
        if (tab.Initializing) { await tab.Ready; return; }

        tab.Initializing = true;
        try
        {
            var env = await GetEnvironmentForSpaceAsync(tab.SpaceName);
            StartupLog.Mark("WebView2 environment created");
            tab.View.DefaultBackgroundColor = WebViewBackColor();   // must be set before EnsureCoreWebView2Async
            if (tab.IsPrivate)
            {
                var opts = env.CreateCoreWebView2ControllerOptions();
                opts.IsInPrivateModeEnabled = true;
                await tab.View.EnsureCoreWebView2Async(env, opts);
            }
            else
            {
                await tab.View.EnsureCoreWebView2Async(env);
            }
            StartupLog.Mark("WebView2 page engine started");
            if (tab.Closed) { KillView(tab.View); return; }
            await WireTabAsync(tab);
            if (tab.Closed) { KillView(tab.View); return; }
            StartupLog.Mark("tab wired (extensions registered)");
            if (!string.IsNullOrEmpty(tab.Url)) tab.View.CoreWebView2?.Navigate(tab.Url);
        }
        catch (Exception ex)
        {
            if (tab.Closed) return;
            tab.Title = "Could not start WebView2";
            if (!_shownInitError)
            {
                _shownInitError = true;
                MessageBox.Show(this,
                    "The WebView2 runtime could not be started.\n\n" + ex.Message +
                    "\n\nInstall the Evergreen WebView2 Runtime from Microsoft if it is missing.",
                    "Lemnis", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        finally
        {
            tab.Initializing = false;
            tab.MarkReady();
        }
    }

    private async Task WireTabAsync(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;
        ApplyEngineSettings(core);
        core.Settings.IsStatusBarEnabled = true;   // link URL preview, bottom-left (drawn by WebView2)
        // Extensions must be in the profile BEFORE the first navigation, or content scripts miss the first page.
        await RegisterExtensionsAsync(tab, core);
        // Every request crosses into this process on the UI thread while the filter is on, so it is only added when
        // something will actually use it (internal ad list on, uBlock Lite not doing the job). Toggling ads later
        // calls ApplyAdFilterToAllTabs().
        RefreshUboState();
        EnsureAdFilter(core);
        WireCrashRecovery(tab, core);   // MainWindow.Crash.cs
        WireSiteSecurity(tab, core);    // MainWindow.SiteInfo.cs
        WirePermissions(tab, core);     // MainWindow.Permissions.cs
        WireNotificationEvents(tab, core); // MainWindow.Notifications.cs
        WireSpeed(core);                // MainWindow.Speed.cs
        WireLinkMenu(tab, core);        // MainWindow.LinkMenu.cs
        WireTextLinkMenu(core);         // MainWindow.TextLink.cs
        WireProtocols(tab, core);       // MainWindow.Protocols.cs
        WireBasicAuth(core);            // MainWindow.BasicAuth.cs
        WireHttpsOnly(core);            // MainWindow.HttpsOnly.cs
        WireSiteBlocker(core);          // MainWindow.SiteBlocker.cs
        WireErrorPage(core);            // MainWindow.ErrorPage.cs
        WireSiteRules(core);            // MainWindow.SiteSettings.cs
        WireSiteUserAgent(core);        // MainWindow.SiteUserAgent.cs
        WirePrivacySignals(core);       // MainWindow.PrivacySignals.cs
        WireCustomShortcuts(core);      // MainWindow.Shortcuts.cs
        WireFonts(core);                // MainWindow.Fonts.cs
        WireCaret(core);                // MainWindow.Caret.cs
        WireHistoryPage(core);          // MainWindow.HistoryPage.cs
        WireGestures(core);             // MainWindow.Gestures.cs
        WireSiteZoom(tab, core);        // MainWindow.SiteZoom.cs
        ApplyDownloadSettings(core);    // MainWindow.Downloads.cs

        core.WebResourceRequested += (s, e) =>
        {
            if (BlockIfAd(core, UrlUtil.HostOf(tab.Url), e))
            {
                tab.BlockedCount++;
                if (tab == _active) UpdateBadge();
            }
        };
        core.NavigationStarting += (s, e) =>
        {
            if (!e.Cancel)
            {
                tab.FaviconGeneration++;
                tab.Icon = null;
                foreach (var pin in _pins)
                    if (pin.LiveTab == tab) pin.Icon = null;
            }
            tab.BlockedCount = 0;
            tab.IsLoading = true;
            if (tab == _active)
            {
                UpdateBadge();
                UpdateLoadingIndicator();
            }
        };
        core.HistoryChanged += (s, e) =>
        {
            if (tab == _active) UpdateNavButtons();
        };
        core.DocumentTitleChanged += (s, e) =>
        {
            tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle) ? core.Source : core.DocumentTitle;
            if (tab == _active) TitleText.Text = tab.Title;
            if (tab.IsPlayingAudio || tab == _mediaTab) UpdateMediaControllerUi();
            UpdatePinUnreadCount(tab);
            QueueSave();
        };
        core.SourceChanged += (s, e) =>
        {
            tab.Url = core.Source;
            if (tab == _active)
            {
                SetAddressText(tab.Url);
                UpdateToolbarState();
                UpdateNavButtons();
                MaybeOfferStoreInstall(tab);   // the Web Store is a single-page app: no NavigationCompleted between extension pages
            }
            if (tab.IsPlayingAudio || tab == _mediaTab) UpdateMediaControllerUi();
            QueueSave();
        };
        core.NavigationCompleted += async (s, e) =>
        {
            tab.IsLoading = false;
            RecordHistory(tab, tab.Title, tab.Url);
            if (tab == _active)
            {
                UpdateLoadingIndicator();
                UpdateNavButtons();
            }
            try { await OnNavigationCompletedAsync(tab); } catch { }
            if (tab.Volume < 0.999) _ = ApplyTabVolumeAsync(tab);   // MainWindow.TabVolume.cs
            CaptureTabThumbnailOnNav(tab);   // MainWindow.TabPreviews.cs
            if (tab == _active) MaybeOfferStoreInstall(tab);
            if (tab == _vizTab) _ = RunVizScriptAsync(tab, MediaVizScript);   // new document: the visualizer script has to be started again
        };
        core.DOMContentLoaded += async (s, e) =>
        {
            try { await ApplySiteStylesAsync(tab); } catch { }
        };
        core.NewWindowRequested += (s, e) =>
        {
            // window.open(...) for sign-in popups (Google/Apple/Microsoft, OAuth, payments) or blank script windows.
            // It must stay LINKED to the opener (window.opener / postMessage / window.close), so it gets a
            // WebView2 handed back through e.NewWindow instead of being re-opened as an unrelated tab.
            if (BlockPopupIfNeeded(tab, e)) return;   // MainWindow.PopupBlocker.cs
            if (IsLinkedPopupRequest(e))
            {
                _ = OpenLinkedPopupAsync(e, tab.SpaceName, core, tab.IsPrivate);   // takes the deferral synchronously
                return;
            }
            e.Handled = true;
            if (string.IsNullOrEmpty(e.Uri)) return;
            _ = AddTabAsync(e.Uri, tab.SpaceName, tab == _active);
        };
        core.DownloadStarting += (s, e) => HandleDownloadStarting(e);
        core.IsDocumentPlayingAudioChanged += (s, e) =>
        {
            tab.IsPlayingAudio = core.IsDocumentPlayingAudio;
            OnTabAudioChanged(tab);
        };
        core.IsMutedChanged += (s, e) =>
        {
            tab.IsMuted = core.IsMuted;
            if (tab.IsPlayingAudio || tab == _mediaTab) UpdateMediaControllerUi();
        };
        core.FaviconChanged += async (s, e) =>
        {
            long generation = ++tab.FaviconGeneration;
            try { await UpdateFaviconAsync(tab, generation); } catch { }
        };
        core.WebMessageReceived += (s, e) => OnWebMessage(tab, e);

        if (!RunFlags.Bench) await core.AddScriptToExecuteOnDocumentCreatedAsync(BootstrapScript);
        try { core.Settings.IsSwipeNavigationEnabled = false; } catch { }
    }

    /// <summary>Silences and unloads a page before disposing it, so a closed tab can never keep playing.</summary>
    private static void KillView(Microsoft.Web.WebView2.Wpf.WebView2 view)
    {
        try
        {
            var core = view.CoreWebView2;
            if (core != null) { core.IsMuted = true; core.Stop(); core.Navigate("about:blank"); }
        }
        catch { }
        try { view.Dispose(); } catch { }
    }

    /// <summary>A closed window must not leave its pages running (audio kept playing from windows whose tabs were never disposed).</summary>
    private void KillAllViews()
    {
        try { if (_peekView != null) ClosePeekView(); } catch { }
        foreach (var pv in _paneViews.ToArray()) { if (pv != null) KillView(pv); }
        var views = new List<Microsoft.Web.WebView2.Wpf.WebView2>();
        try { foreach (var sp in _spaces) foreach (var t in sp.Tabs) views.Add(t.View); } catch { }
        try { foreach (var pin in _pins) if (pin.LiveTab != null) views.Add(pin.LiveTab.View); } catch { }
        foreach (var v in views.Distinct()) KillView(v);
    }

    private async Task CloseTabAsync(BrowserTab tab)
    {
        var ownerPin = _pins.FirstOrDefault(p => p.LiveTab == tab);
        if (ownerPin != null)
        {
            bool wasActivePin = tab == _active;
            if (tab == _mediaTab) OnMediaTabClosed();
            PrimaryHost.Children.Remove(tab.View);
            tab.Closed = true; KillView(tab.View);
            ownerPin.LiveTab = null;
            ownerPin.IsActive = false;

            if (wasActivePin)
            {
                _active = null;
                if (_current != null && _current.Tabs.Count > 0)
                {
                    int cidx = Math.Clamp(_current.ActiveIndex, 0, _current.Tabs.Count - 1);
                    await ActivateTabAsync(_current.Tabs[cidx]);
                }
                else
                {
                    await AddTabAsync(null, _current?.Name, true);
                }
            }
            QueueSave();
            return;
        }

        var space = _spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (space is null) return;

        PushClosedTabUrl(tab.Url, tab.IsPrivate, tab.Title);

        int idx = space.Tabs.IndexOf(tab);
        bool wasActive = tab == _active;

        _syncingSelection = true;
        space.Tabs.Remove(tab);
        _syncingSelection = false;

        if (tab == _mediaTab) OnMediaTabClosed();

        PrimaryHost.Children.Remove(tab.View);
        tab.Closed = true; KillView(tab.View);

        if (wasActive)
        {
            _active = null;
            if (space.Tabs.Count == 0)
                await AddTabAsync(null, space.Name, true);
            else
                await ActivateTabAsync(space.Tabs[Math.Min(idx, space.Tabs.Count - 1)]);
        }
        QueueSave();
    }

    private async void TabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection) return;
        if (sender is ListBox lb && lb.SelectedItem is BrowserTab t)
        {
            CloseOverlays();
            await ActivateTabAsync(t);
        }
    }

    private async void TabClose_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t) await CloseTabAsync(t);
    }

    private async void Pin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PinnedSite pin) return;
        CloseOverlays();
        if (pin.LiveTab is null)
        {
            pin.LiveTab = new BrowserTab(pin.Url, _current?.Name ?? _settings.ActiveSpace)
            {
                Title = string.IsNullOrWhiteSpace(pin.Title) ? pin.Url : pin.Title,
                Icon = pin.Icon
            };
        }
        await ActivateTabAsync(pin.LiveTab);
    }
}

using System.Windows.Media;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

public partial class MainWindow
{
        // ---------------------------------------------------------------- Zen-style media controller

    private void WireMediaControllerUi()
    {
        BuildMediaVisualizer();
        BuildDynamicIsland();   // MainWindow.Island.cs: the notch + hover controller replace the sidebar card
        MediaDismissBtn.Click += (_, _) =>
        {
            _mediaTab = null;
            _mediaPausedByUser = false;
            UpdateMediaControllerUi();
        };
        MediaJumpBtn.Click += async (_, _) => await JumpToMediaTabAsync();
        MediaPlayPauseBtn.Click += async (_, _) => await ToggleMediaPlayPauseAsync();
        IconMediaBtn.Click += async (_, _) => await ToggleMediaPlayPauseAsync();
        IconMediaBtn.MouseRightButtonUp += (_, _) => ToggleMediaMute();
        MediaPrevBtn.Click += async (_, _) => await MediaStepTrackAsync(-1);
        MediaNextBtn.Click += async (_, _) => await MediaStepTrackAsync(1);
        MediaMuteBtn.Click += (_, _) => ToggleMediaMute();
    }

    private IEnumerable<BrowserTab> AllLiveTabs() =>
        _spaces.SelectMany(s => s.Tabs).Concat(AllPinnedSites().Select(p => p.LiveTab).OfType<BrowserTab>());

    private void OnTabAudioChanged(BrowserTab tab)
    {
        if (tab.IsPlayingAudio)
        {
            _mediaTab = tab;
            _mediaPausedByUser = false;
        }
        else if (tab == _mediaTab && !_mediaPausedByUser)
        {
            var other = AllLiveTabs().FirstOrDefault(t => t != tab && t.IsPlayingAudio);
            if (other != null) _mediaTab = other;
        }
        if (!tab.IsPlayingAudio) StartMediaGrace();
        UpdateMediaControllerUi();
    }

    private void OnMediaTabClosed()
    {
        _mediaTab = AllLiveTabs().FirstOrDefault(t => t.IsPlayingAudio);
        _mediaPausedByUser = false;
        UpdateMediaControllerUi();
    }

    private void UpdateMediaControllerUi()
    {
        // You are looking at the playing tab: if some OTHER tab is making sound, the card follows that one instead.
        if (_mediaTab != null && _mediaTab == _active)
        {
            var elsewhere = AllLiveTabs().FirstOrDefault(t => t != _active && t.IsPlayingAudio);
            if (elsewhere != null)
            {
                _mediaTab = elsewhere;
                _mediaPausedByUser = false;
            }
        }

        // The dynamic island shows for any tab that is playing (also the one you are on), while it plays, is paused from the island, or just stopped.
        var tab = _mediaTab;
        bool show = tab != null && (tab.IsPlayingAudio || _mediaPausedByUser || DateTime.UtcNow < _mediaGraceUntil);
        if (tab is null || !show)
        {
            _islandHasMedia = false;
            RefreshIsland();
            IconMediaBtn.Visibility = Visibility.Collapsed;
            SyncMediaVisualizer(false);
            return;
        }

        _islandHasMedia = true;
        IconMediaBtn.Visibility = Visibility.Collapsed;   // media lives in the dynamic island only
        SyncMediaVisualizer(false);   // the little equalizer is gone

        MediaTitleText.Text = string.IsNullOrWhiteSpace(tab.Title) ? "Playing media" : tab.Title;
        UpdateIslandPill(tab);
        RefreshIsland();
        string host = UrlUtil.HostOf(tab.Url);
        MediaHostText.Text = string.IsNullOrEmpty(host) ? tab.SpaceName : host;

        if (tab.Icon != null)
        {
            MediaFaviconImg.Source = tab.Icon;
            MediaFaviconImg.Visibility = Visibility.Visible;
            MediaLetterText.Visibility = Visibility.Collapsed;
        }
        else
        {
            MediaFaviconImg.Source = null;
            MediaFaviconImg.Visibility = Visibility.Collapsed;
            MediaLetterText.Text = tab.Letter == "·" ? "♫" : tab.Letter;
            MediaLetterText.Visibility = Visibility.Visible;
        }

        bool isPlaying = tab.IsPlayingAudio && !_mediaPausedByUser;
        string playGlyph = isPlaying ? "⏸" : "▶";
        MediaPlayPauseBtn.Content = playGlyph;
        IconMediaBtn.Content = playGlyph;
        IconMediaBtn.ToolTip = $"{MediaTitleText.Text} ({(isPlaying ? "Click to pause" : "Click to play")}, right-click to mute)";

        bool muted = tab.IsMuted || (tab.View.CoreWebView2?.IsMuted ?? false);
        MediaMuteBtn.Content = muted ? "🔇" : "🔊";
    }

    private async Task JumpToMediaTabAsync()
    {
        if (_mediaTab is null) return;
        CloseOverlays();
        var sp = _spaces.FirstOrDefault(s => s.Tabs.Contains(_mediaTab));
        if (sp is null)
        {
            // Pinned live tab
            await ActivateTabAsync(_mediaTab);
            return;
        }
        if (_current != sp)
        {
            sp.ActiveIndex = sp.Tabs.IndexOf(_mediaTab);
            await SwitchSpaceAsync(sp);
        }
        else
        {
            await ActivateTabAsync(_mediaTab);
        }
    }

    private async Task ToggleMediaPlayPauseAsync()
    {
        var core = _mediaTab?.View.CoreWebView2;
        if (core is null) return;
        const string js = """
        (() => {
          const media = Array.from(document.querySelectorAll('video, audio'))
            .sort((a, b) => (b.paused ? 0 : 1) - (a.paused ? 0 : 1))[0];
          if (media) {
            if (media.paused) { media.play(); return 'playing'; }
            media.pause();
            return 'paused';
          }
          const btn = document.querySelector('.ytp-play-button, [data-testid="control-button-playpause"], [aria-label="Pause" i], [aria-label="Play" i]');
          if (btn) { btn.click(); return 'toggled'; }
          return 'none';
        })();
        """;
        try
        {
            string res = await core.ExecuteScriptAsync(js);
            if (res.Contains("paused")) _mediaPausedByUser = true;
            else if (res.Contains("playing")) _mediaPausedByUser = false;
            else _mediaPausedByUser = !_mediaPausedByUser;
            UpdateMediaControllerUi();
        }
        catch { }
    }

    private async Task MediaStepTrackAsync(int dir)
    {
        var core = _mediaTab?.View.CoreWebView2;
        if (core is null) return;
        string js = dir < 0
            ? """
              (() => {
                const isClickable = el => el && el.offsetParent !== null && !el.disabled && el.getAttribute('aria-disabled') !== 'true';
                const selectors = [
                  '#navigation-button-up button',
                  'ytmusic-player-bar .previous-button',
                  '.ytp-prev-button',
                  '[data-testid="control-button-skip-back"]',
                  'button[aria-label*="Previous" i]',
                  'button[title*="Previous" i]',
                  '[role="button"][aria-label*="Previous" i]',
                  '[aria-label*="Prev track" i]'
                ];
                for (const sel of selectors) {
                  const list = document.querySelectorAll(sel);
                  for (const btn of list) {
                    if (isClickable(btn)) { btn.click(); return 'clicked'; }
                  }
                }
                const media = Array.from(document.querySelectorAll('video, audio'))
                  .filter(m => !isNaN(m.duration) || !m.paused)
                  .sort((a, b) => (b.paused ? 0 : 1) - (a.paused ? 0 : 1) || ((b.duration || 0) - (a.duration || 0)))[0];
                if (media) {
                  media.currentTime = media.currentTime > 5 ? 0 : Math.max(0, media.currentTime - 10);
                  return 'seeked';
                }
                return 'none';
              })();
              """
            : """
              (() => {
                const isClickable = el => el && el.offsetParent !== null && !el.disabled && el.getAttribute('aria-disabled') !== 'true';
                const selectors = [
                  '#navigation-button-down button',
                  'ytmusic-player-bar .next-button',
                  '.ytp-next-button',
                  '[data-testid="control-button-skip-forward"]',
                  'button[aria-label*="Next" i]',
                  'button[title*="Next" i]',
                  '[role="button"][aria-label*="Next" i]',
                  '[aria-label*="Next track" i]'
                ];
                for (const sel of selectors) {
                  const list = document.querySelectorAll(sel);
                  for (const btn of list) {
                    if (isClickable(btn)) { btn.click(); return 'clicked'; }
                  }
                }
                const media = Array.from(document.querySelectorAll('video, audio'))
                  .filter(m => !isNaN(m.duration) || !m.paused)
                  .sort((a, b) => (b.paused ? 0 : 1) - (a.paused ? 0 : 1) || ((b.duration || 0) - (a.duration || 0)))[0];
                if (media) {
                  const dur = isFinite(media.duration) ? media.duration : media.currentTime + 10;
                  media.currentTime = Math.min(dur, media.currentTime + 10);
                  return 'seeked';
                }
                return 'none';
              })();
              """;
        try { await core.ExecuteScriptAsync(js); } catch { }
    }

    private void TabContextMute_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab tab) return;
        var core = tab.View.CoreWebView2;
        bool mute = !tab.IsMuted;
        tab.IsMuted = mute;
        if (core != null) core.IsMuted = mute;
        if (tab == _mediaTab) UpdateMediaControllerUi();
        ShowToast(mute ? "Tab muted" : "Tab unmuted");
    }

    private void ToggleMediaMute()
    {
        var core = _mediaTab?.View.CoreWebView2;
        if (core is null || _mediaTab is null) return;
        core.IsMuted = !core.IsMuted;
        _mediaTab.IsMuted = core.IsMuted;
        UpdateMediaControllerUi();
    }
}

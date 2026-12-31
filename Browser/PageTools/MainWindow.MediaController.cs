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
    private bool _syncingHorizontalMediaVolume;

    private void WireMediaControllerUi()
    {
        BuildMediaVisualizer();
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
        HorizontalMediaJumpBtn.Click += async (_, _) => await JumpToMediaTabAsync(HorizontalMediaController.Tag as BrowserTab);
        HorizontalMediaPrevBtn.Click += async (_, _) => await MediaStepTrackAsync(-1, HorizontalMediaController.Tag as BrowserTab);
        HorizontalMediaPlayPauseBtn.Click += async (_, _) => await ToggleMediaPlayPauseAsync(HorizontalMediaController.Tag as BrowserTab);
        HorizontalMediaNextBtn.Click += async (_, _) => await MediaStepTrackAsync(1, HorizontalMediaController.Tag as BrowserTab);
        HorizontalMediaMuteBtn.Click += (_, _) => ToggleMediaMute(HorizontalMediaController.Tag as BrowserTab);
        HorizontalMediaVolumeSlider.ValueChanged += (_, e) =>
        {
            if (_syncingHorizontalMediaVolume || HorizontalMediaController.Tag is not BrowserTab tab) return;
            tab.Volume = e.NewValue / 100.0;
            _ = ApplyTabVolumeAsync(tab);
        };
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
        if (_mediaTab != null && _mediaTab == _active)
        {
            var elsewhere = AllLiveTabs().FirstOrDefault(t => t != _active && t.IsPlayingAudio);
            if (elsewhere != null)
            {
                _mediaTab = elsewhere;
                _mediaPausedByUser = false;
            }
        }

        var tabs = AllLiveTabs()
            .Distinct()
            .Where(t => t.IsPlayingAudio && !t.Closed)
            .ToList();
        if (_mediaTab is not null
            && (_mediaPausedByUser || DateTime.UtcNow < _mediaGraceUntil)
            && !tabs.Contains(_mediaTab))
        {
            tabs.Insert(0, _mediaTab);
        }

        MediaCardsHost.Children.Clear();
        foreach (var tab in tabs)
            MediaCardsHost.Children.Add(CreateMediaCard(tab));

        MediaCardsScroll.Visibility = _settings.VerticalTabs && tabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var horizontalMediaTab = tabs.FirstOrDefault();
        HorizontalMediaController.Tag = horizontalMediaTab;
        HorizontalMediaController.Visibility = !_settings.VerticalTabs && horizontalMediaTab != null
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (horizontalMediaTab != null)
        {
            HorizontalMediaFavicon.Source = horizontalMediaTab.Icon;
            HorizontalMediaTitleText.Text = string.IsNullOrWhiteSpace(horizontalMediaTab.Title)
                ? "Playing media"
                : horizontalMediaTab.Title;
            HorizontalMediaHostText.Text = UrlUtil.HostOf(horizontalMediaTab.Url);
            HorizontalMediaJumpBtn.ToolTip = $"Switch to {HorizontalMediaTitleText.Text}";
            HorizontalMediaPlayPauseBtn.Content =
                horizontalMediaTab.IsPlayingAudio && !(horizontalMediaTab == _mediaTab && _mediaPausedByUser) ? "⏸" : "▶";
            HorizontalMediaMuteBtn.Content =
                horizontalMediaTab.IsMuted || (horizontalMediaTab.View.CoreWebView2?.IsMuted ?? false) ? "🔇" : "🔊";
            _syncingHorizontalMediaVolume = true;
            HorizontalMediaVolumeSlider.Value = Math.Clamp(horizontalMediaTab.Volume * 100, 0, 100);
            _syncingHorizontalMediaVolume = false;
        }
        MediaControllerCard.Visibility = Visibility.Collapsed;
        IconMediaBtn.Visibility = Visibility.Collapsed;
        SyncMediaVisualizer(false);
    }

    private Border CreateMediaCard(BrowserTab tab)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 8, 10, 8),
            Margin = new Thickness(0, 0, 0, 8),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "ActiveTabBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

        var content = new StackPanel();
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };

        var pip = CreateMediaButton("⧉", "Float video");
        pip.Click += async (_, _) => await FloatVideoInTabAsync(tab);
        actions.Children.Add(pip);

        bool muted = tab.IsMuted || (tab.View.CoreWebView2?.IsMuted ?? false);
        var mute = CreateMediaButton(muted ? "🔇" : "🔊", "Mute / unmute tab");
        mute.Click += (_, _) => ToggleMediaMute(tab);
        actions.Children.Add(mute);
        DockPanel.SetDock(actions, Dock.Right);
        header.Children.Add(actions);

        var jump = new Button
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            ToolTip = "Switch to playing tab"
        };
        jump.SetResourceReference(Button.StyleProperty, "GhostButton");
        jump.Click += async (_, _) => await JumpToMediaTabAsync(tab);

        var info = new Grid();
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        info.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var icon = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(6),
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        if (tab.Icon is not null)
        {
            var image = new Image
            {
                Source = tab.Icon,
                Width = 16,
                Height = 16,
                Stretch = Stretch.Uniform,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            icon.Child = image;
        }
        else
        {
            icon.Child = new TextBlock
            {
                Text = tab.Letter == "·" ? "♫" : tab.Letter,
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        info.Children.Add(icon);

        var labels = new StackPanel { Margin = new Thickness(6, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center };
        labels.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(tab.Title) ? "Playing media" : tab.Title,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        string host = UrlUtil.HostOf(tab.Url);
        var hostLabel = new TextBlock
        {
            Text = string.IsNullOrEmpty(host) ? tab.SpaceName : host,
            FontSize = 10.5,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        hostLabel.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        labels.Children.Add(hostLabel);
        Grid.SetColumn(labels, 1);
        info.Children.Add(labels);
        jump.Content = info;
        header.Children.Add(jump);
        content.Children.Add(header);

        var controls = new Grid { Margin = new Thickness(4, 0, 4, 0) };
        for (int i = 0; i < 3; i++)
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var previous = CreateMediaButton("⏮", "Previous / restart");
        previous.HorizontalAlignment = HorizontalAlignment.Left;
        previous.Click += async (_, _) => await MediaStepTrackAsync(-1, tab);
        Grid.SetColumn(previous, 0);
        controls.Children.Add(previous);

        var playPause = CreateMediaButton(tab.IsPlayingAudio && !(tab == _mediaTab && _mediaPausedByUser) ? "⏸" : "▶", "Play / pause");
        playPause.FontSize = 14;
        playPause.HorizontalAlignment = HorizontalAlignment.Center;
        playPause.Click += async (_, _) => await ToggleMediaPlayPauseAsync(tab);
        Grid.SetColumn(playPause, 1);
        controls.Children.Add(playPause);

        var next = CreateMediaButton("⏭", "Next / skip");
        next.HorizontalAlignment = HorizontalAlignment.Right;
        next.Click += async (_, _) => await MediaStepTrackAsync(1, tab);
        Grid.SetColumn(next, 2);
        controls.Children.Add(next);
        content.Children.Add(controls);
        card.Child = content;
        return card;
    }

    private Button CreateMediaButton(string content, string tooltip)
    {
        var button = new Button
        {
            Content = content,
            Width = 22,
            Height = 22,
            Padding = new Thickness(0),
            FontSize = 10,
            ToolTip = tooltip
        };
        button.SetResourceReference(Button.StyleProperty, "GhostButton");
        return button;
    }

    private async Task JumpToMediaTabAsync(BrowserTab? target = null)
    {
        var tab = target ?? _mediaTab;
        if (tab is null) return;
        CloseOverlays();
        var sp = _spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (sp is null)
        {
            // Pinned live tab
            await ActivateTabAsync(tab);
            return;
        }
        if (_current != sp)
        {
            sp.ActiveIndex = sp.Tabs.IndexOf(tab);
            await SwitchSpaceAsync(sp);
        }
        else
        {
            await ActivateTabAsync(tab);
        }
    }

    private async Task ToggleMediaPlayPauseAsync(BrowserTab? target = null)
    {
        var tab = target ?? _mediaTab;
        var core = tab?.View.CoreWebView2;
        if (core is null) return;
        if (tab != _mediaTab)
        {
            _mediaTab = tab;
            _mediaPausedByUser = false;
        }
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

    private async Task MediaStepTrackAsync(int dir, BrowserTab? target = null)
    {
        var core = (target ?? _mediaTab)?.View.CoreWebView2;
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
        UpdateMediaControllerUi();
        ShowToast(mute ? "Tab muted" : "Tab unmuted");
    }

    private void ToggleMediaMute(BrowserTab? target = null)
    {
        var tab = target ?? _mediaTab;
        var core = tab?.View.CoreWebView2;
        if (core is null || tab is null) return;
        core.IsMuted = !core.IsMuted;
        tab.IsMuted = core.IsMuted;
        UpdateMediaControllerUi();
    }
}

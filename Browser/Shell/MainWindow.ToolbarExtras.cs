using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Small toolbar extras that sit with Home / Reload: a one-click mute/unmute button for the current tab.
public partial class MainWindow
{
    private Button? _toolbarMuteButton;

    private void InitToolbarExtras()
    {
        UpdateToolbarExtras();
    }

    private void UpdateToolbarExtras()
    {
        try
        {
            if (!_settings.ToolbarMuteButton)
            {
                if (_toolbarMuteButton != null) _toolbarMuteButton.Visibility = Visibility.Collapsed;
                return;
            }
            if (_toolbarMuteButton == null)
            {
                _toolbarMuteButton = new Button
                {
                    FontFamily = SiteIconFont,
                    FontSize = 13,
                    Focusable = false,
                    Width = 30,
                    Content = "\uE767",
                };
                if (TryFindResource("GhostButton") is Style st) _toolbarMuteButton.Style = st;
                System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_toolbarMuteButton, true);
                _toolbarMuteButton.Click += (_, _) =>
                {
                    if (_active?.View.CoreWebView2 == null) { ShowToast("Open a page first"); return; }
                    ToggleMediaMute(_active);
                    UpdateToolbarExtras();
                    ShowToast(_active.IsMuted ? "Tab muted" : "Tab unmuted", seconds: 2);
                };
                var host = AddressControlHost;
                int at = _homeButton != null && ReferenceEquals(_homeButton.Parent, host)
                    ? host.Children.IndexOf(_homeButton)
                    : host.Children.IndexOf(ReloadButton);
                host.Children.Insert(at >= 0 ? at + 1 : host.Children.Count, _toolbarMuteButton);
            }
            bool muted = _active?.IsMuted == true;
            _toolbarMuteButton.Content = muted ? "\uE74F" : "\uE767";
            _toolbarMuteButton.ToolTip = muted ? "Unmute this tab" : "Mute this tab (or middle-click a tab to close it)";
            _toolbarMuteButton.Visibility = Visibility.Visible;
        }
        catch { }
    }

    private void AddToolbarExtrasSettingsRows()
    {
        AddRow("Tabs", "mutebtn", "Toolbar & clicks", "\uE767", "\uE767",
            "Show Mute button in toolbar", "One click mutes or unmutes sound in the current tab",
            SettingCheck(() => _settings.ToolbarMuteButton, v => { _settings.ToolbarMuteButton = v; UpdateToolbarExtras(); }),
            extraWords: "mute sound audio volume toolbar button silence");
        AddRow("Keyboard & Mouse", "middleclick", "Mouse", "\uE765", "\uE765",
            "Middle-click a tab to close it", "Click a tab with the mouse wheel button to close it immediately",
            SettingCheck(() => _settings.MiddleClickCloseTab, v => _settings.MiddleClickCloseTab = v),
            extraWords: "middle click wheel close tab mouse");
        var palBtn = MakeDialogButton("Open");
        palBtn.Click += (_, _) => OpenCommandPalette();
        AddRow("Keyboard & Mouse", "palette", "Command palette", "\uE76E", "\uE76E",
            "Command palette", "Run any browser action, switch tabs or search bookmarks by typing. Use > for commands only, @ for tabs. Type > in the address bar for a quick fallback.",
            palBtn, extraWords: "command palette actions launcher ctrl shift m fuzzy run");
    }
}

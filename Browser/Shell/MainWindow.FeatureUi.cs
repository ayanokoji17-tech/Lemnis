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
        // ---------------------------------------------------------------- state

    private readonly WebView2?[] _paneViews = new WebView2?[5];
    private WebView2? _peekView;
    private string _peekUrl = "";
    private string _lastShortcutKey = "";
    private DateTime _lastShortcutTime = DateTime.MinValue;

    private BrowserTab? _mediaTab;
    private bool _mediaPausedByUser;

    private void WireFeatureUi()
    {
        WireMediaControllerUi();
        WireSearchBrowserFeatures();
        WireSplitDrag();
        WirePinLock();          // MainWindow.PinLock.cs
        AdButton.Click += (s, e) => ToggleAds();
        PauseButton.Click += (s, e) => TogglePauseSite();
        DarkButton.Click += (s, e) => ToggleDarkSite();
        QuickDarkButton.Click += (s, e) => ToggleDarkSite();
        ReaderButton.Click += async (s, e) => { CloseOverlays(); await ToggleReaderAsync(); };
        QuickReaderButton.Click += async (s, e) => await ToggleReaderAsync();
        PickButton.Click += async (s, e) => await StartPickerAsync();
        QuickPickButton.Click += async (s, e) => await StartPickerAsync();
        KeepAwakeButton.Click += (s, e) => ToggleKeepAwake();
        SplitButton.Click += (s, e) => CycleSplit();
        QuickSplitButton.Click += (s, e) => CycleSplit();
        TabLayoutButton.Click += (s, e) =>
        {
            _settings.VerticalTabs = !_settings.VerticalTabs;
            ApplyLayoutState();
            QueueSave();
        };
        SidebarSizeButton.Click += (s, e) =>
        {
            _settings.WideSidebar = !_settings.WideSidebar;
            ApplyLayoutState(animate: true);
            QueueSave();
        };

        PeekCloseButton.Click += (s, e) => CloseOverlays();
        PeekOpenButton.Click += async (s, e) =>
        {
            string u = _peekUrl;
            CloseOverlays();
            if (u.Length > 0) await AddTabAsync(u);
        };

        foreach (var tb in new[] { Pane2UrlBox, Pane3UrlBox, Pane4UrlBox })
            tb.KeyDown += PaneUrl_KeyDown;


        HistoryList.ItemsSource = _historyItems;
        DownloadsList.ItemsSource = _downloadItems;
        HistoryList.MouseDoubleClick += async (s, e) =>
        {
            int idx = HistoryList.SelectedIndex;
            if (idx < 0 || idx >= _historyDisplayUrls.Count) return;
            string url = _historyDisplayUrls[idx];
            CloseOverlays();
            await AddTabAsync(url);
        };
        ClearHistoryBtn.Click += (s, e) =>
        {
            _settings.History.Clear();
            RefreshHistoryAndDownloadsUi();
            QueueSave();
        };
        ReopenClosedTabBtn.Click += async (s, e) =>
        {
            CloseOverlays();
            await ReopenLastClosedTabAsync();
        };
    }
}

using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Xml.Linq;

namespace Lemnis;

public partial class MainWindow
{
    private static readonly HttpClient FeedHttp = new() { Timeout = TimeSpan.FromSeconds(8) };
    private int _setupStep;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    // ApplyGlassBackdrop() lives in MainWindow.Mica.cs

    private void WireSearchBrowserFeatures()
    {
        QuickPrivateTabButton.Click += async (_, _) => await OpenPrivateTabAsync();
        QuickPipButton.Click += async (_, _) => await FloatVideoInTabAsync(_active ?? _mediaTab);
        MediaPipBtn.Click += async (_, _) => await FloatVideoInTabAsync(_mediaTab ?? _active);
        QuickTranslateButton.Click += async (_, _) => await TranslateActiveAsync();

        AutoFloatVideoCheck.IsChecked = _settings.AutoFloatVideo;
        AutoFloatVideoCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.AutoFloatVideo = AutoFloatVideoCheck.IsChecked == true;
            QueueSave();
        };

        // Site CSS editor
        CssSitesList.SelectionChanged += (_, _) =>
        {
            if (CssSitesList.SelectedItem is string host)
            {
                CssHostBox.Text = host;
                CssEditorBox.Text = _settings.CustomCssByHost.TryGetValue(host, out var css) ? css : "";
            }
        };
        CssSaveBtn.Click += (_, _) => SaveCustomCss();
        CssClearBtn.Click += (_, _) => ClearCustomCss();

        // Importers & Setup Wizard
        ImportChromeBtn.Click += (_, _) => ImportFromChromium("Chrome", @"Google\Chrome\User Data\Default\Bookmarks", ImportStatusText);
        ImportEdgeBtn.Click += (_, _) => ImportFromChromium("Edge", @"Microsoft\Edge\User Data\Default\Bookmarks", ImportStatusText);
        ImportArcBtn.Click += async (_, _) => await ImportFromArcJsonAsync(ImportStatusText);
        RunSetupWizardBtn.Click += (_, _) => OpenSetupWizard(0);

        // Pin folders & Infinite Folders (MainWindow.InfiniteFolder.cs)
        FoldersList.ItemsSource = _folderItems;
        AddFolderBtn.Click += async (_, _) => await AddPinFolderAsync();
        RefreshFeedsBtn.Click += async (_, _) => await RefreshLiveFeedsAsync();
        OpenFolderBtn.Click += (_, _) => OpenSelectedPinFolder();
        RemoveFolderBtn.Click += (_, _) => RemoveSelectedPinFolder();
        FoldersList.MouseDoubleClick += (_, _) => OpenSelectedPinFolder();

        // Setup Wizard buttons
        SetupThemeLightBtn.Click += (_, _) => ApplySetupPreset("Search Light", false);
        SetupThemeDarkBtn.Click += (_, _) => ApplySetupPreset("Search Dark", false);
        SetupThemeGlassBtn.Click += (_, _) => ApplySetupPreset("Search Light", true);

        SetupGradNoneBtn.Click += (_, _) => ApplySetupGradient(false, "#FFFFFF", "#DFE8F5", "#171717", 135);
        SetupGradAuroraBtn.Click += (_, _) => ApplySetupGradient(true, "#0F172A", "#312E81", "#38BDF8", 135);
        SetupGradOceanBtn.Click += (_, _) => ApplySetupGradient(true, "#E0F2FE", "#BAE6FD", "#0284C7", 135);
        SetupGradSunsetBtn.Click += (_, _) => ApplySetupGradient(true, "#FEF3C7", "#FECDD3", "#E11D48", 135);
        SetupGradForestBtn.Click += (_, _) => ApplySetupGradient(true, "#ECFDF5", "#A7F3D0", "#059669", 135);
        SetupGradMidnightBtn.Click += (_, _) => ApplySetupGradient(true, "#111827", "#1F2937", "#A78BFA", 135);

        SetupCardNameBox.TextChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.CardName = (SetupCardNameBox.Text ?? "").Trim();
        };

        foreach (var sw in new[] { SetupSwRose, SetupSwBlue, SetupSwMint, SetupSwCream, SetupSwLav, SetupSwStone })
        {
            sw.Click += (s, _) =>
            {
                if (s is not Button b || b.Tag is not string hex || _current is null) return;
                _current.ColorHex = hex;
                _settings.TintWindowWithSpace = true;
                _settings.SecondaryColor = hex;
                ApplyTheme();
                QueueSave();
            };
        }

        SetupLayoutSideBtn.Click += (_, _) => { _settings.VerticalTabs = true; _settings.WideSidebar = true; ApplyLayoutState(true); QueueSave(); };
        SetupLayoutIconsBtn.Click += (_, _) => { _settings.VerticalTabs = true; _settings.WideSidebar = false; ApplyLayoutState(true); QueueSave(); };
        SetupLayoutTopBtn.Click += (_, _) => { _settings.VerticalTabs = false; ApplyLayoutState(true); QueueSave(); };

        SetupSearchEcoBtn.Click += (_, _) => SetSetupSearch("https://www.ecosia.org/search?q={0}", "Ecosia");
        SetupSearchGoogleBtn.Click += (_, _) => SetSetupSearch("https://www.google.com/search?q={0}", "Google");
        SetupSearchBingBtn.Click += (_, _) => SetSetupSearch("https://www.bing.com/search?q={0}", "Bing");

        SetupImportChromeBtn.Click += (_, _) => ImportFromChromium("Chrome", @"Google\Chrome\User Data\Default\Bookmarks", SetupImportStatusText);
        SetupImportEdgeBtn.Click += (_, _) => ImportFromChromium("Edge", @"Microsoft\Edge\User Data\Default\Bookmarks", SetupImportStatusText);
        SetupImportArcBtn.Click += async (_, _) => await ImportFromArcJsonAsync(SetupImportStatusText);
        SetupBgBtn.Click += (_, _) => PickNewTabWallpaper();

        SetupSkipBtn.Click += (_, _) => { if (_setupKeeperOnly) DismissKeeperChoice(); else FinishSetupWizard(); };
        SetupBackBtn.Click += (_, _) => ShowSetupStep(_setupStep - 1);
        SetupNextBtn.Click += (_, _) =>
        {
            if (_setupKeeperOnly) ConfirmKeeperChoice();
            else if (_setupStep < LastSetupStep) ShowSetupStep(_setupStep + 1);
            else FinishSetupWizard();
        };
    }

    // ---------------------------------------------------------------- Setup Wizard

    // steps: 0 password manager, 1 look, 2 search and import, 3 quiet and fast
    private const int LastSetupStep = 3;
    private static int FirstSetupStep => RunFlags.IsGuest ? 1 : 0;   // guest windows get no extensions

    private void OpenSetupWizard(int step, bool keeperOnly = false)
    {
        if (keeperOnly && RunFlags.IsGuest) { ShowToast("Guest windows have no extensions"); return; }
        _setupKeeperOnly = keeperOnly;
        PrepareKeeperStep();
        SetupAdsCheck.IsChecked = _settings.AdsEnabled;
        SetupSleepCheck.IsChecked = _settings.AutoSuspendMinutes > 0;
        SetupAutoPipCheck.IsChecked = _settings.AutoFloatVideo;
        _loadingUi = true;
        SetupCardNameBox.Text = _settings.CardName ?? "";
        _loadingUi = false;
        SetupImportStatusText.Text = "";
        ShowSetupStep(step);
        ShowOverlay(SetupOverlay);
    }

    private void ShowSetupStep(int step)
    {
        _setupStep = Math.Clamp(step, FirstSetupStep, LastSetupStep);
        var panels = new FrameworkElement[] { SetupStepKeeper, SetupStep0, SetupStep1, SetupStep2 };
        for (int i = 0; i < panels.Length; i++) panels[i].Visibility = i == _setupStep ? Visibility.Visible : Visibility.Collapsed;
        SetupStepLabel.Text = _setupKeeperOnly ? "" : $"Step {_setupStep - FirstSetupStep + 1} of {LastSetupStep - FirstSetupStep + 1}";
        SetupBackBtn.Visibility = !_setupKeeperOnly && _setupStep > FirstSetupStep ? Visibility.Visible : Visibility.Collapsed;
        SetupSkipBtn.Content = _setupKeeperOnly ? "Not now" : "Skip";
        SetupNextBtn.Content = _setupKeeperOnly ? "Done" : _setupStep == LastSetupStep ? "Start Browsing" : "Next";
    }

    private void FinishSetupWizard()
    {
        _settings.AdsEnabled = SetupAdsCheck.IsChecked == true;
        ApplyAdFilterToAllTabs();
        _settings.PreventCrossSiteTracking = _settings.AdsEnabled;
        _settings.AutoFloatVideo = SetupAutoPipCheck.IsChecked == true;
        if (SetupSleepCheck.IsChecked == true && _settings.AutoSuspendMinutes <= 0)
            _settings.AutoSuspendMinutes = 2;
        if (!string.IsNullOrWhiteSpace(SetupCardNameBox.Text))
            _settings.CardName = SetupCardNameBox.Text.Trim();
        _settings.SetupCompleted = true;
        if (!RunFlags.IsGuest) ApplyKeeperChoice();

        LoadSettingsToUi();
        UpdateToolbarState();
        QueueSave();
        ShowStartPage();
        PromptForNameIfNeeded();   // skipped if a card name was already set in setup
    }

    private void ApplySetupGradient(bool useGradient, string primary, string secondary, string accent, double angle)
    {
        _settings.UseGradient = useGradient;
        _settings.ThemePreset = useGradient ? "Custom" : "Search Light";
        _settings.PrimaryColor = primary;
        _settings.SecondaryColor = secondary;
        _settings.AccentColor = accent;
        _settings.GradientAngle = angle;
        LoadSettingsToUi();
        ApplyTheme();
        QueueSave();
    }

    private void ApplySetupPreset(string presetName, bool glass)
    {
        _settings.ThemePreset = presetName;
        _settings.GlassWindow = glass && MicaSupported;
        if (Presets.TryGetValue(presetName, out var pr))
        {
            _settings.PrimaryColor = pr.P;
            _settings.SecondaryColor = pr.S;
            _settings.AccentColor = pr.A;
        }
        LoadSettingsToUi();
        ApplyTheme();
        ApplyGlassBackdrop();
        QueueSave();
    }

    private void SetSetupSearch(string template, string label)
    {
        _settings.DefaultSearchTemplate = template;
        _loadingUi = true;
        DefaultSearchCombo.SelectedItem = label;
        _loadingUi = false;
        QueueSave();
        ShowToast($"Search set to {label}");
    }

    // ---------------------------------------------------------------- Private tabs & Floating video (PiP)

    private async Task OpenPrivateTabAsync(string? url = null)
    {
        CloseOverlays();
        var tab = await AddTabAsync(url, _current?.Name, true, isPrivate: true);
        tab.Title = "Private tab";
        ShowToast("Opened Private tab");
    }

    private async Task FloatVideoInTabAsync(BrowserTab? tab, bool forceEnter = false)
    {
        var core = tab?.View.CoreWebView2;
        if (core is null) return;
        string js = forceEnter
            ? """
              (() => {
                const v = Array.from(document.querySelectorAll('video')).find(x => !x.paused && x.readyState > 0) || document.querySelector('video');
                if (!v || document.pictureInPictureElement) return 'none';
                v.requestPictureInPicture().catch(() => {});
                return 'pip';
              })();
              """
            : """
              (() => {
                if (document.pictureInPictureElement) {
                  document.exitPictureInPicture().catch(() => {});
                  return 'exit';
                }
                const v = Array.from(document.querySelectorAll('video')).find(x => !x.paused && x.readyState > 0) || document.querySelector('video');
                if (!v) return 'none';
                v.requestPictureInPicture().catch(() => {});
                return 'pip';
              })();
              """;
        try
        {
            string res;
            if (forceEnter)
            {
                // Entering PiP needs a user gesture; a plain script has none, so run it through the dev tools with userGesture on.
                try
                {
                    string payload = System.Text.Json.JsonSerializer.Serialize(new { expression = js, userGesture = true, returnByValue = true });
                    res = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", payload);
                }
                catch
                {
                    res = await core.ExecuteScriptAsync(js);
                }
            }
            else
            {
                res = await core.ExecuteScriptAsync(js);
            }
            if (res.Contains("pip")) ShowToast("Floating video");
            else if (res.Contains("exit")) ShowToast("Returned video to tab");
            else if (!forceEnter) ShowToast("No video found on page");
        }
        catch { }
    }

    /// <summary>Back in the tab: the floating video returns into the page (auto picture-in-picture, the other half).</summary>
    private async Task ReturnFloatingVideoAsync(BrowserTab tab)
    {
        try
        {
            await Task.Delay(250);   // let the tab finish waking up first
            if (tab != _active) return;
            var core = tab.View.CoreWebView2;
            if (core is null) return;
            await core.ExecuteScriptAsync("(() => { if (document.pictureInPictureElement) document.exitPictureInPicture().catch(() => {}); })();");
        }
        catch { }
    }

    // ---------------------------------------------------------------- Translate & Address bar commands

    private void TranslateActivePage()
    {
        if (_active is null || string.IsNullOrWhiteSpace(_active.Url)) return;
        if (_active.Url.Contains("translate.google.", StringComparison.OrdinalIgnoreCase))
        {
            ShowToast("Page is already translated");
            return;
        }
        string target = "https://translate.google.com/translate?sl=auto&tl=en&u=" + Uri.EscapeDataString(_active.Url);
        _active.View.CoreWebView2?.Navigate(target);
    }

    private async Task<bool> TryHandleAddressCommandAsync(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return false;
        string t = raw.Trim();
        if (!t.StartsWith('>')) return false;

        string cmd = t.Substring(1).Trim().ToLowerInvariant();

        // ">ext <store link or id>" installs straight from the address bar
        if (cmd.StartsWith("ext ") || cmd.StartsWith("extension "))
        {
            string arg = t.Substring(1).Trim();
            arg = arg.Substring(arg.IndexOf(' ') + 1).Trim();
            CloseOverlays();
            if (ExtensionStore.ParseId(arg) is { } extId)
                await InstallFromStorePageAsync(extId, arg.Contains("microsoftedge", StringComparison.OrdinalIgnoreCase) ? "edge" : "chrome");
            else
                ShowToast("Paste a Chrome Web Store link or extension ID after >ext");
            return true;
        }

        if (await TryHandleBasicsCommandAsync(cmd)) return true;   // MainWindow.BrowserBasics.cs

        switch (cmd)
        {
            case "ext":
            case "exts":
            case "extensions":
                CloseOverlays();
                OpenExtensionsWindow();
                return true;
            case "diag":
            case "diagnostics":
            case "drm":
            case "passkeys":
            case "ram":
                CloseOverlays();
                await RunDiagnosticsAsync();
                return true;
            case "default":
            case "defaultbrowser":
                CloseOverlays();
                MakeDefaultBrowser();
                return true;
            case "fullscreen":
                CloseOverlays();
                ToggleWindowFullscreen();
                return true;
            case "settings":
                ShowOverlay(SettingsOverlay);
                return true;
            case "about":
                CloseOverlays();
                OpenAboutWindow();
                return true;
            case "setup":
                OpenSetupWizard(0);
                return true;
            case "passwords":
                OpenSetupWizard(0, keeperOnly: true);
                return true;
            case "history":
                CloseOverlays();
                OpenHistoryTab();
                return true;
            case "downloads":
                CloseOverlays();
                OpenDownloadsPanel();
                return true;
            case "bookmarks":
            case "bm":
                CloseOverlays();
                OpenBookmarksPanel();
                return true;
            case "bookmark":
                CloseOverlays();
                ToggleBookmark();
                return true;
            case "switch":
            case "tabs list":
                CloseOverlays();
                OpenTabSwitcher();
                return true;
            case "awake":
                CloseOverlays();
                ToggleKeepAwakeForHost(_active?.Url);
                return true;
            case "find":
                CloseOverlays();
                OpenFindBar();
                return true;
            case "hidden":
                CloseOverlays();
                OpenHiddenHerePanel();
                return true;
            case "duplicate":
                CloseOverlays();
                DuplicateActiveTab();
                return true;
            case "puzzle":
                CloseOverlays();
                ShowExtensionMenu();
                return true;
            case "css":
            case "style":
                NavCssRadio.IsChecked = true;
                LoadCssSection();
                ShowOverlay(SettingsOverlay);
                return true;
            case "reader":
                CloseOverlays();
                await ToggleReaderAsync();
                return true;
            case "dark":
                CloseOverlays();
                ToggleDarkSite();
                return true;
            case "split":
                CloseOverlays();
                CycleSplit();
                return true;
            case "pip":
            case "float":
                CloseOverlays();
                await FloatVideoInTabAsync(_active ?? _mediaTab);
                return true;
            case "private":
                await OpenPrivateTabAsync();
                return true;
            case "translate":
                CloseOverlays();
                TranslateActivePage();
                return true;
            case "markdown":
            case "md":
                CloseOverlays();
                await ExportPageMarkdownAsync();
                return true;
            case "screenshot":
            case "capture":
            case "fullshot":
            case "fullpage":
                CloseOverlays();
                await ShotFullPageAsync();   // MainWindow.FullShot.cs (was the visible area only)
                return true;
            case "tabs top":
                _settings.VerticalTabs = false;
                ApplyLayoutState(true);
                QueueSave();
                return true;
            case "tabs side":
                _settings.VerticalTabs = true;
                _settings.WideSidebar = true;
                ApplyLayoutState(true);
                QueueSave();
                return true;
            case "icons":
                _settings.VerticalTabs = true;
                _settings.WideSidebar = false;
                ApplyLayoutState(true);
                QueueSave();
                return true;
            case "clear":
                CloseOverlays();
                OpenClearDataDialog();
                return true;
            default:
                ShowToast("Commands: >settings >extensions >ext <link> >diag >css >pip >private >reader >dark >split >translate", null, "Undo", 8);
                return true;
        }
    }

    // ---------------------------------------------------------------- Unread counts on pins

    private void UpdatePinUnreadCount(BrowserTab tab)
    {
        int count = 0;
        if (!string.IsNullOrWhiteSpace(tab.Title))
        {
            var m = Regex.Match(tab.Title, @"^\s*[\(\[](\d{1,3})[\)\]]");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int parsed))
                count = parsed;
        }

        string host = UrlUtil.HostOf(tab.Url);
        foreach (var pin in _pins)
        {
            if (pin.LiveTab == tab || (host.Length > 0 && UrlUtil.HostOf(pin.Url) == host))
                pin.UnreadCount = count;
        }
    }

    // ---------------------------------------------------------------- Per-site Custom CSS

    private void LoadCssSection()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (!string.IsNullOrEmpty(host))
        {
            CssHostBox.Text = host;
            CssEditorBox.Text = _settings.CustomCssByHost.TryGetValue(host, out var css) ? css : "";
        }
        CssSitesList.ItemsSource = null;
        CssSitesList.ItemsSource = _settings.CustomCssByHost.Keys.OrderBy(k => k).ToList();
    }

    private void SaveCustomCss()
    {
        string host = CssHostBox.Text.Trim().ToLowerInvariant();
        if (host.Contains("://")) host = UrlUtil.HostOf(host);
        if (string.IsNullOrWhiteSpace(host)) return;

        string css = CssEditorBox.Text ?? "";
        if (string.IsNullOrWhiteSpace(css))
            _settings.CustomCssByHost.Remove(host);
        else
            _settings.CustomCssByHost[host] = css;

        QueueSave();
        LoadCssSection();
        if (_active != null) _ = ApplySiteStylesAsync(_active);
        ShowToast($"Saved CSS for {host}");
    }

    private void ClearCustomCss()
    {
        string host = CssHostBox.Text.Trim().ToLowerInvariant();
        if (host.Contains("://")) host = UrlUtil.HostOf(host);
        if (string.IsNullOrWhiteSpace(host)) return;

        _settings.CustomCssByHost.Remove(host);
        CssEditorBox.Text = "";
        QueueSave();
        LoadCssSection();
        if (_active != null) _ = ApplySiteStylesAsync(_active);
        ShowToast($"Removed CSS for {host}");
    }

    // ---------------------------------------------------------------- Coming from Arc / Chrome / Edge Importer

    private void ImportFromChromium(string browserName, string relativeBookmarksPath, TextBlock statusTarget)
    {
        try
        {
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), relativeBookmarksPath);
            if (!File.Exists(file))
            {
                statusTarget.Text = $"{browserName} bookmarks file not found on this PC.";
                return;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var imported = new List<(string Title, string Url)>();
            if (doc.RootElement.TryGetProperty("roots", out var roots))
            {
                foreach (var prop in roots.EnumerateObject())
                    CollectChromiumUrls(prop.Value, imported);
            }

            int addedPins = AddImportedPins(imported);
            int addedMarks = 0;
            if (doc.RootElement.TryGetProperty("roots", out var tree))
                foreach (var prop in tree.EnumerateObject())
                    addedMarks += ImportBookmarkTree(prop.Value, prop.Name == "other" ? "Other" : "");
            statusTarget.Text = $"Imported {addedMarks} new {browserName} bookmarks ({addedPins} added to Pins).";
            BookmarksChanged();
        }
        catch (Exception ex)
        {
            statusTarget.Text = $"Could not import {browserName}: {ex.Message}";
        }
    }

    private static void CollectChromiumUrls(JsonElement node, List<(string Title, string Url)> results)
    {
        if (node.ValueKind != JsonValueKind.Object) return;
        if (node.TryGetProperty("type", out var tp) && tp.GetString() == "url"
            && node.TryGetProperty("url", out var u))
        {
            string url = u.GetString() ?? "";
            string name = node.TryGetProperty("name", out var n) ? (n.GetString() ?? url) : url;
            if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                results.Add((name, url));
        }
        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
                CollectChromiumUrls(child, results);
        }
    }

    private async Task ImportFromArcJsonAsync(TextBlock statusTarget)
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select Arc StorableSidebar.json",
                Filter = "JSON files (*.json)|*.json|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != true) return;

            using var doc = JsonDocument.Parse(File.ReadAllText(dlg.FileName));
            var imported = new List<(string Title, string Url)>();
            CollectArcUrls(doc.RootElement, imported);
            int addedPins = AddImportedPins(imported);
            statusTarget.Text = $"Imported {imported.Count} Arc links ({addedPins} added to Pins).";
            QueueSave();
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            statusTarget.Text = "Could not import Arc JSON: " + ex.Message;
        }
    }

    private static void CollectArcUrls(JsonElement node, List<(string Title, string Url)> results)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            if (node.TryGetProperty("savedURL", out var su) && su.ValueKind == JsonValueKind.String)
            {
                string url = su.GetString() ?? "";
                string title = node.TryGetProperty("savedTitle", out var st) ? (st.GetString() ?? url) : url;
                if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                    results.Add((title, url));
            }
            foreach (var p in node.EnumerateObject())
                CollectArcUrls(p.Value, results);
        }
        else if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in node.EnumerateArray())
                CollectArcUrls(el, results);
        }
    }

    private int AddImportedPins(List<(string Title, string Url)> imported)
    {
        int added = 0;
        foreach (var (title, url) in imported)
        {
            if (_pins.Any(p => SameSite(p.Url, url))) continue;
            var pin = new PinnedSite
            {
                Url = url,
                Title = string.IsNullOrWhiteSpace(title) ? UrlUtil.HostOf(url) : title
            };
            pin.LoadIcon();
            _pins.Add(pin);
            added++;
        }
        if (added > 0) SyncPinsToCurrentSpace();
        return added;
    }

    // Pin folders / Infinite Folders: see Browser/Library/MainWindow.InfiniteFolder.cs
}

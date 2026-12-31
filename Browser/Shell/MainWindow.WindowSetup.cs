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
    // ---------------------------------------------------------------- wiring

    private void WireUi()
    {
        NewTabModeCombo.ItemsSource = new[] { "Home", "Zen bar", "Dia bar" };
        ThemePresetCombo.ItemsSource = new[] { "Search Light", "Search Dark", "Midnight", "Daylight", "Forest", "Sunset", "Custom" };

        MinButton.Click += (s, e) => WindowState = WindowState.Minimized;
        MaxButton.Click += (s, e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        CloseButton.Click += (s, e) => Close();

        WireAddressInput(AddressBox);
        WireAddressInput(CompactAddressBox);
        WireAddressInput(HorizontalAddressBox);
        SearchButton.Click += async (s, e) => await NavigateActiveAsync(AddressBox.Text);
        HorizontalGoButton.Click += async (s, e) => await NavigateActiveAsync(HorizontalAddressBox.Text);

        BackButton.Click += (s, e) => GoBackActive();
        ForwardButton.Click += (s, e) => GoForwardActive();
        ReloadButton.Click += (s, e) => ReloadActive();
        HorizontalBackButton.Click += (s, e) => GoBackActive();
        HorizontalForwardButton.Click += (s, e) => GoForwardActive();
        HorizontalReloadButton.Click += (s, e) => ReloadActive();
        HorizontalStarButton.Click += (_, _) => OnStarClicked();
        IconBackBtn.Click += (s, e) => GoBackActive();
        IconForwardBtn.Click += (s, e) => GoForwardActive();
        IconReloadBtn.Click += (s, e) => ReloadActive();

        NewTabButton.Click += async (s, e) => await NewTabAsync();
        TopNewTabButton.Click += async (s, e) => await NewTabAsync();
        IconNewTabBtn.Click += async (s, e) => await NewTabAsync();

        SidebarToggleBtn.Click += (s, e) => ToggleSidebar();
        SidebarSplitter.DragDelta += (s, e) =>
        {
            if (!_settings.SidebarVisible) return;
            SidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, null);
            double curW = SidebarColumn.Width.Value;
            if (curW < 120 && _settings.WideSidebar)
            {
                _settings.WideSidebar = false;
                SidebarWidePanel.Visibility = Visibility.Collapsed;
                SidebarIconsPanel.Visibility = Visibility.Visible;
                UpdateToolbarState();
            }
            else if (curW >= 120 && !_settings.WideSidebar)
            {
                _settings.WideSidebar = true;
                SidebarWidePanel.Visibility = Visibility.Visible;
                SidebarIconsPanel.Visibility = Visibility.Collapsed;
                UpdateToolbarState();
            }
        };
        SidebarSplitter.DragCompleted += (s, e) =>
        {
            if (!_settings.SidebarVisible) return;
            double w = SidebarColumn.Width.Value;
            if (w < 120)
            {
                _settings.WideSidebar = false;
            }
            else
            {
                _settings.WideSidebar = true;
                _settings.SidebarWidth = Math.Clamp(w, 170, 460);
            }
            ApplyLayoutState(animate: false);
            QueueSave();
        };
        SidebarFoldIconsBtn.Click += (s, e) =>
        {
            _settings.WideSidebar = false;
            ApplyLayoutState(animate: true);
            QueueSave();
        };
        IconExpandBtn.Click += (s, e) =>
        {
            _settings.WideSidebar = true;
            ApplyLayoutState(animate: true);
            QueueSave();
        };

        AddSpaceButton.Click += (s, e) => OpenSpaceEditPopover(null);
        HorizontalAddSpaceButton.Click += (s, e) => OpenSpaceEditPopover(null);
        HorizontalRenameSpaceButton.Click += (s, e) => OpenSpaceEditPopover(_current);
        HorizontalSpaceColorButton.Click += (s, e) => ToggleSpaceColorPopover();
        HorizontalPrevSpaceButton.Click += async (s, e) => await SwitchSpaceByAsync(-1);
        HorizontalNextSpaceButton.Click += async (s, e) => await SwitchSpaceByAsync(1);
        SpaceHeaderBtn.Click += (s, e) => OpenSpaceEditPopover(_current);
        PrevSpaceBtn.Click += async (s, e) => await SwitchSpaceByAsync(-1);
        NextSpaceBtn.Click += async (s, e) => await SwitchSpaceByAsync(1);
        SpaceEditCloseBtn.Click += (s, e) => SpaceEditPopover.Visibility = Visibility.Collapsed;
        SpaceEditSaveBtn.Click += async (s, e) => await CommitSpaceEditAsync();
        SpaceNameEditBox.KeyDown += async (s, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await CommitSpaceEditAsync(); }
            else if (e.Key == Key.Escape) { e.Handled = true; SpaceEditPopover.Visibility = Visibility.Collapsed; }
        };

        SpaceColorButton.Click += (s, e) => ToggleSpaceColorPopover();
        SpacePopoverCloseBtn.Click += (s, e) => SpaceColorPopover.Visibility = Visibility.Collapsed;
        SpacePopoverCustomBtn.Click += (s, e) =>
        {
            SpaceColorPopover.Visibility = Visibility.Collapsed;
            NavAppearanceRadio.IsChecked = true;
            ShowOverlay(SettingsOverlay);
        };
        foreach (var sw in new[] { SwatchRoseBtn, SwatchBlueBtn, SwatchMintBtn, SwatchCreamBtn, SwatchLavenderBtn, SwatchStoneBtn, SwatchDarkBtn })
            sw.Click += SpaceSwatch_Click;

        SpaceList.SelectionChanged += async (s, e) =>
        {
            if (_syncingSelection || !_ready) return;
            if (SpaceList.SelectedItem is SpaceInfo sp && sp != _current)
            {
                SpaceColorPopover.Visibility = Visibility.Collapsed;
                CloseOverlays();
                await SwitchSpaceAsync(sp);
            }
        };
        HorizontalSpaceCombo.SelectionChanged += async (_, _) =>
        {
            if (_syncingSelection || !_ready) return;
            if (HorizontalSpaceCombo.SelectedItem is SpaceInfo sp && sp != _current)
                await SwitchSpaceAsync(sp);
        };
        HorizontalPinScroll.PreviewMouseWheel += (_, e) =>
        {
            HorizontalPinScroll.ScrollToHorizontalOffset(HorizontalPinScroll.HorizontalOffset - e.Delta);
            e.Handled = true;
        };
        TabList.SelectionChanged += TabSelectionChanged;
        TopTabList.SelectionChanged += TabSelectionChanged;
        IconTabList.SelectionChanged += TabSelectionChanged;
        SidebarTabsScroll.PreviewMouseWheel += (_, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0) return;
            SidebarTabsScroll.ScrollToVerticalOffset(SidebarTabsScroll.VerticalOffset - e.Delta * 0.5);
            e.Handled = true;
        };

        SettingsButton.Click += (s, e) =>
        {
            if (SettingsOverlay.Visibility == Visibility.Visible) CloseOverlays();
            else ShowOverlay(SettingsOverlay);
        };
        SettingsCloseButton.Click += (s, e) => CloseOverlays();
        HistoryButton.Click += (s, e) => OpenHistoryTab();

        NewTabModeCombo.SelectionChanged += (s, e) =>
        {
            if (_loadingUi) return;
            _settings.NewTabMode = NewTabModeCombo.SelectedItem as string ?? "Home";
            QueueSave();
        };
        ThemePresetCombo.SelectionChanged += ThemePresetCombo_SelectionChanged;

        foreach (var tb in new[] { PrimaryColorBox, SecondaryColorBox, AccentColorBox })
        {
            tb.LostFocus += (s, e) => CommitColors();
            tb.KeyDown += (s, e) => { if (e.Key == Key.Enter) CommitColors(); };
        }
        WireTextColor();   // MainWindow.TextColor.cs
        foreach (var cb in new[] { UseGradientCheck, IsolateSpacesCheck, GeneralAutofillCheck, TintWindowWithSpaceCheck, UseLetterFaviconsCheck, GlassWindowCheck })
            cb.Click += SettingsCheckChanged;

        // ctrl-t-ZenBox
        ZenBox.PreviewKeyDown += (s, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.T) { e.Handled = true; _ = NewTabAsync(); } };
        ZenBox.KeyDown += async (s, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await OpenFromBarAsync(ZenBox.Text); }
        };

        DiaGoButton.Click += async (_, _) => await OpenFromBarAsync(DiaBox.Text);
        HomeBgButton.Click += (_, _) => PickNewTabWallpaper();
        ClearBgButton.Click += (_, _) => ClearNewTabWallpaper();
        SettingsChooseBgBtn.Click += (_, _) => PickNewTabWallpaper();
        SettingsClearBgBtn.Click += (_, _) => ClearNewTabWallpaper();
        DiaBox.TextChanged += (_, _) => DiaPlaceholder.Visibility = string.IsNullOrEmpty(DiaBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        // ctrl-t-DiaBox
        DiaBox.PreviewKeyDown += (s, e) => { if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.T) { e.Handled = true; _ = NewTabAsync(); } };
        DiaBox.KeyDown += async (s, e) =>
        {
            if (e.Key == Key.Enter) { e.Handled = true; await OpenFromBarAsync(DiaBox.Text); }
        };

        ToastUndoButton.Click += (s, e) =>
        {
            _toastTimer.Stop();
            ToastPill.Visibility = Visibility.Collapsed;
            var act = _toastUndoAction;
            _toastUndoAction = null;
            act?.Invoke();
        };

        WireFeatureUi();
        WireExtendedSettingsControls();
        WireSwipe();
    }

    private void WireAddressInput(TextBox box)
    {
        box.PreviewKeyDown += (s, e) =>
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0 && e.Key == Key.T)
            {
                e.Handled = true;
                _ = NewTabAsync();
            }
        };
        box.KeyDown += async (s, e) =>
        {
            if (e.Key == Key.Enter)
            {
                e.Handled = true;
                await NavigateActiveAsync(box.Text);
            }
        };
        box.GotKeyboardFocus += (s, e) => box.SelectAll();
    }

    private void GoBackActive()
    {
        var c = _active?.View.CoreWebView2;
        if (c != null && c.CanGoBack) c.GoBack();
    }

    private void GoForwardActive()
    {
        var c = _active?.View.CoreWebView2;
        if (c != null && c.CanGoForward) c.GoForward();
    }

    private void ReloadActive()
    {
        var c = _active?.View.CoreWebView2;
        if (c != null) c.Reload();
    }

    private async Task OnLoadedAsync()
    {
        try
        {
            StartupLog.Mark("window loaded");
            if (!_secondary) { AutofillStore.PurgeCards(); _ = Task.Run(() => { try { AdBlocker.Load(); } catch { } }); }

            if (!_secondary)
                foreach (var p in _settings.Pins)
                    _pins.Add(p);
            PinList.ItemsSource = _pins;
            IconPinList.ItemsSource = _pins;
            HorizontalPinList.ItemsSource = _pins;
            HomeQuickPins.ItemsSource = _pins;

            SpaceList.ItemsSource = _spaces;
            HorizontalSpaceCombo.ItemsSource = _spaces;
            foreach (var saved in (_parentSpaces ?? _settings.Spaces).ToList())
            {
                var sp = _secondary ? CloneSpaceForNewWindow(saved) : saved;   // an extra window gets its own copy of each Space (own tabs, own pins)
                _spaces.Add(sp);
                // Fresh start: tabs from the last session are NOT reopened. The active Space opens one new tab
                // (SwitchSpaceAsync); other Spaces open one when you switch to them.
                if (_secondary || !_settings.ContinueWhereLeftOff) sp.SavedTabs = new();
            }
            if (_spaces.Count == 0)
                foreach (var sp in SpaceInfo.Defaults()) _spaces.Add(sp);
            SplitPinsPerSpace();   // MainWindow.SpacePins.cs: pinned sites are per Space

            LoadSettingsToUi();
            InitColorWheelAndSettings();
            InitGradientEditors();
            InitTabPhysics();
            InitExtendedFeatures();
            ApplyTheme();
            ApplyLayoutState();
            ApplyGlassBackdrop();

            if (!_settings.SetupCompleted && !_secondary)
                OpenSetupWizard(0);   // first step: choose a password manager
            else
            {
                ShowStartPage();
                // updated from a version with the Vault: ask once
                if (!_secondary && !_settings.PasswordManagerChosen && !RunFlags.IsGuest && !RunFlags.Bench && _settings.ExtensionsEnabled)
                    OpenSetupWizard(0, keeperOnly: true);
            }

            StartupLog.Mark("UI ready, starting first tab");
            string wantSpace = _startSpaceName ?? _settings.ActiveSpace;
            var start = _spaces.FirstOrDefault(s => s.Name == wantSpace) ?? _spaces[0];
            await SwitchSpaceAsync(start);
            StartupLog.Mark("first tab active");

            _ready = true;
            if (RunFlags.Bench) ShowToast("Benchmark mode: plain engine, no extensions, ad filter or injected scripts", seconds: 10);
            UpdateToolbarState();
            _suspendTimer.Start();
            if (!_secondary) { StartExtensionMaintenance(); StartUpdateCheck(); }
            RefreshExtensionDock();

            // first start (or first start after the card was added): ask for the name. During first-run setup it comes after the wizard.
            if (!_secondary && _settings.SetupCompleted && !_setupKeeperOnly) PromptForNameIfNeeded();
            DrainExternalUrls();
            WireBackButtonMenu();   // MainWindow.PageTools.cs
            InitToolbarExtras();    // MainWindow.ToolbarExtras.cs (toolbar mute toggle, etc.)
            InitSessionGuardStartup(); // MainWindow.SessionGuard.cs (snapshot timer + crash-restore offer)
            if (!_secondary && _settings.SetupCompleted && !_setupKeeperOnly && _pendingExternal.Count == 0) OfferDefaultBrowserOnce();

            // Defer non-critical startup chores so the window and first tab appear immediately
            _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    foreach (var p in _pins) p.LoadIcon();
                    if (!_secondary)
                    {
                        _ = Task.Run(() => { try { DefaultBrowser.RefreshIfStale(); } catch { } });
                        BuildJumpList();   // MainWindow.JumpList.cs
                        UpdateClipboardListener();   // MainWindow.LinkClipboard.cs
                        SyncOnStart();     // MainWindow.FolderSync.cs
                    }
                }
                catch { }
            }));
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Lemnis failed to start: " + ex.Message, "Lemnis",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        bool minimized = WindowState == WindowState.Minimized;
        if (_active != null) SetMemoryLevel(_active, minimized);   // minimized: the visible page also drops to the lowest memory level
        if (minimized) TrimMemory();
        bool max = WindowState == WindowState.Maximized;
        Root.Margin = new Thickness(0);   // WM_GETMINMAXINFO (MainWindow.Swipe.cs) fits the maximized window to the work area exactly
        ApplyLayoutState(animate: false);
        MaxButton.Content = max ? "\uE923" : "\uE922";
        if (!minimized) ScheduleRecoverDisplay();
    }

    // ---------------------------------------------------------------- environments

    private Task<CoreWebView2Environment> GetEnvironmentForSpaceAsync(string spaceName)
    {
        string key = EnvKeyFor(spaceName);

        if (!_envCache.TryGetValue(key, out var task))
        {
            string folder = Path.Combine(BrowserSettings.DataDir, "Profiles", key);
            Directory.CreateDirectory(folder);
            task = CreateEnvironmentAsync(folder);   // MainWindow.Extensions.cs: low-RAM switches, extensions on
            _envCache[key] = task;
        }
        return task;
    }
}

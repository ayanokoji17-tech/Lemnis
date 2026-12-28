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

public partial class MainWindow : Window
{
    public static readonly DependencyProperty UseLetterFaviconsProperty =
        DependencyProperty.Register(nameof(UseLetterFavicons), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    public bool UseLetterFavicons
    {
        get => (bool)GetValue(UseLetterFaviconsProperty);
        set => SetValue(UseLetterFaviconsProperty, value);
    }

    private readonly BrowserSettings _settings;
    private readonly ObservableCollection<SpaceInfo> _spaces = new();
    private readonly ObservableCollection<PinnedSite> _pins = new();
    // shared by every window: one engine environment per profile folder (a second one with other options would be refused)
    private static readonly Dictionary<string, Task<CoreWebView2Environment>> _envCache = new();
    /// <summary>Every open full browser window (the first one plus any from Ctrl+N or a tab dragged out).</summary>
    internal static readonly List<MainWindow> AllWindows = new();
    private readonly bool _secondary;            // an extra window: it does not own saving of Spaces/session or the start-up chores
    private bool _isPrimaryOwner;                // becomes true for the surviving window if the original window is closed
    private readonly string? _startSpaceName;
    private readonly DispatcherTimer _saveTimer;
    private readonly DispatcherTimer _suspendTimer;
    private readonly DispatcherTimer _toastTimer;
    private readonly bool _isolationActive;

    private SpaceInfo? _current;
    private BrowserTab? _active;
    private bool _ready;
    private bool _loadingUi;
    private bool _syncingSelection;
    private bool _shownInitError;
    private Action? _toastUndoAction;
    private readonly List<SpaceInfo>? _parentSpaces;

    private static readonly Dictionary<string, (string P, string S, string A)> Presets = new()
    {
        ["Search Light"] = ("#FFFFFF", "#DFE8F5", "#171717"),   // Primary = the window ground Search Light really paints
        ["Search Dark"] = ("#1C1C1C", "#23252A", "#F2F2F2"),    // Primary = the window ground Search Dark really paints
        ["Midnight"] = ("#1A1B26", "#16161E", "#7AA2F7"),
        ["Daylight"] = ("#F5F5F7", "#E8E8EC", "#3B6EF5"),
        ["Forest"] = ("#1B2A22", "#14211A", "#9ECE6A"),
        ["Sunset"] = ("#2A1B26", "#1F141D", "#FF9E64"),
    };

    private Border[] Overlays => _nameOverlay == null
        ? new[] { SettingsOverlay, ZenOverlay, DiaOverlay, PeekOverlay, SetupOverlay }
        : new[] { SettingsOverlay, ZenOverlay, DiaOverlay, PeekOverlay, SetupOverlay, _nameOverlay };

    public MainWindow() : this(null, null, null, null) { }

    /// <summary>
    /// An extra window (Ctrl+N, a tab dragged out of the sidebar): a full copy of the window you get on launch (sidebar, Spaces,
    /// new tab page), with one tab. It shares the settings object, so history, bookmarks and the theme are the same everywhere,
    /// but it has its own Spaces and tabs. The first window keeps saving the Spaces/session; closing any window changes nothing in the others.
    /// </summary>
    internal MainWindow(MainWindow? parent, string? startUrl, string? spaceName, Point? atScreenDip)
    {
        _secondary = parent != null;
        _isPrimaryOwner = parent == null;
        _startSpaceName = spaceName;
        if (parent != null)
        {
            parent.SyncPinsToCurrentSpace();
            _parentSpaces = parent._spaces.ToList();
        }
        AllWindows.Add(this);
        Closed += (_, _) => { OnWindowRemoved(); KillAllViews(); };
        _settings = parent?._settings ?? BrowserSettings.Load();
        _isolationActive = _settings.IsolateSpaceProfiles;
        StartupLog.Mark("settings loaded");
        InitializeComponent();
        if (parent != null) PlaceLikeParent(parent, atScreenDip);
        if (!string.IsNullOrWhiteSpace(startUrl)) _pendingExternal.Add(startUrl!);
        BuildSiteInfoButton();   // MainWindow.SiteInfo.cs
        BuildTextureUi();        // MainWindow.Texture.cs
        BuildPageMenuButton();   // MainWindow.PageMenu.cs
        StartupLog.Mark("XAML built");

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _saveTimer.Tick += (s, e) => { _saveTimer.Stop(); SaveNow(); };
        _suspendTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _suspendTimer.Tick += async (s, e) => await OnSuspendTickAsync();
        _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
        _toastTimer.Tick += (s, e) => { _toastTimer.Stop(); ToastPill.Visibility = Visibility.Collapsed; _toastUndoAction = null; };

        WireUi();
        InitTemplateEvents();
        PreviewKeyDown += OnWindowPreviewKeyDown;
        Loaded += (_, _) => ApplyProfileTitle();   // MainWindow.Profiles.cs
        WireGuestCleanup();   // MainWindow.Guest.cs
        Loaded += async (s, e) => await OnLoadedAsync();
        Closing += OnClosingClearData;   // MainWindow.ExitClear.cs (must come first: it can postpone the close)
        Closing += (s, e) =>
        {
            if (e.Cancel) return;
            bool last = AllWindows.All(w => ReferenceEquals(w, this));   // other windows keep running: only the last one shuts things down
            if (last) SyncOnClose();
            SaveNow();
            if (last) { ExternalLaunch.Stop(); ApplyStagedUpdateOnExit(); }
        };
        StateChanged += OnStateChanged;
        WireDisplayRecovery();
        WireSuggestions();
    }

    private void OnWindowRemoved()
    {
        AllWindows.Remove(this);
        try
        {
            if (AllWindows.Count > 0)
            {
                if (_isPrimaryOwner)
                {
                    _isPrimaryOwner = false;
                    AllWindows[0]._isPrimaryOwner = true;
                }
                if (Application.Current != null && ReferenceEquals(Application.Current.MainWindow, this))
                    Application.Current.MainWindow = AllWindows[0];
            }
        }
        catch { }
    }

    /// <summary>Opens the new window like the one it came from: same size (and maximised if that one is), nudged down-right; or under the pointer for a dragged-out tab.</summary>
    private void PlaceLikeParent(MainWindow parent, Point? atScreenDip)
    {
        try
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Rect b = parent.RestoreBounds;
            if (b.IsEmpty) b = new Rect(parent.Left, parent.Top, parent.ActualWidth, parent.ActualHeight);
            double w = b.Width > 100 ? b.Width : Width, h = b.Height > 100 ? b.Height : Height;
            double left = b.Left + 32, top = b.Top + 32;
            if (atScreenDip is Point at) { left = at.X - w / 2; top = at.Y - 20; }
            double vl = SystemParameters.VirtualScreenLeft, vt = SystemParameters.VirtualScreenTop;
            double vr = vl + SystemParameters.VirtualScreenWidth, vb = vt + SystemParameters.VirtualScreenHeight;
            left = Math.Max(vl, Math.Min(left, vr - 120));
            top = Math.Max(vt, Math.Min(top, vb - 120));
            Width = w; Height = h; Left = left; Top = top;
            if (parent.WindowState == WindowState.Maximized && atScreenDip is null) WindowState = WindowState.Maximized;
        }
        catch { }
    }

    private static SpaceInfo CloneSpaceForNewWindow(SpaceInfo src)
    {
        try
        {
            var copy = System.Text.Json.JsonSerializer.Deserialize<SpaceInfo>(System.Text.Json.JsonSerializer.Serialize(src));
            if (copy != null) return copy;
        }
        catch { }
        return new SpaceInfo { Name = src.Name, ColorHex = src.ColorHex };
    }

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
        SearchButton.Click += async (s, e) => await NavigateActiveAsync(AddressBox.Text);

        BackButton.Click += (s, e) => GoBackActive();
        ForwardButton.Click += (s, e) => GoForwardActive();
        ReloadButton.Click += (s, e) => ReloadActive();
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
        TabList.SelectionChanged += TabSelectionChanged;
        TopTabList.SelectionChanged += TabSelectionChanged;
        IconTabList.SelectionChanged += TabSelectionChanged;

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
            HomeQuickPins.ItemsSource = _pins;

            SpaceList.ItemsSource = _spaces;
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

    // ---------------------------------------------------------------- spaces

    private SpaceInfo? _editingSpace;
    private static readonly string[] SpacePalette = { "#DFE8F5", "#F3E0E3", "#DCEFDF", "#EFE3C4", "#E6DCF4", "#E9E7E2" };

    private bool _snapTheme;   // true while switching Space: the shell colour changes at once instead of fading from the old Space's colour (that fade looked like the old Space flickering in)

    private async Task SwitchSpaceAsync(SpaceInfo space, int slideDirection = 0)
    {
        int oldIdx = _current != null ? _spaces.IndexOf(_current) : -1;
        int newIdx = _spaces.IndexOf(space);
        if (slideDirection == 0 && oldIdx >= 0 && newIdx >= 0 && oldIdx != newIdx)
            slideDirection = newIdx > oldIdx ? 1 : -1;

        SyncPinsToCurrentSpace();   // keep the Space we are leaving as it is
        _snapTheme = true;
        _current = space;
        ShowPinsOfSpace(space);   // the pin lists now show this Space's own pins
        LoadSpaceTheme(space);   // MainWindow.SpaceThemes.cs: each Space keeps its own theme
        _settings.ActiveSpace = space.Name;

        _syncingSelection = true;
        SpaceList.SelectedItem = space;
        TabList.ItemsSource = space.Tabs;
        TopTabList.ItemsSource = space.Tabs;
        IconTabList.ItemsSource = space.Tabs;
        _syncingSelection = false;

        UpdateSpaceVisuals();
        _snapTheme = false;

        if (_ready && slideDirection != 0)
            AnimatePopIn(TabsSlideContainer, slideY: 0, slideX: slideDirection * 24, ms: 190, fromOpacity: 0.7);

        if (space.Tabs.Count == 0 && _settings.ContinueWhereLeftOff && space.SavedTabs.Count > 0)
        {
            // "Continue where I left off": recreate the saved tabs; pages only load when you open each tab (low RAM)
            foreach (var st in space.SavedTabs.ToList())
            {
                var rt = new BrowserTab(st.Url, space.Name);
                if (!string.IsNullOrWhiteSpace(st.Title)) rt.Title = st.Title;
                rt.GroupName = st.GroupName ?? ""; rt.GroupColor = st.GroupColor ?? ""; rt.GroupCollapsed = st.GroupCollapsed;
                space.Tabs.Add(rt);
            }
            space.SavedTabs = new();
        }
        if (space.Tabs.Count == 0)
        {
            await AddTabAsync(null, space.Name, true);
        }
        else
        {
            int idx = Math.Clamp(space.ActiveIndex, 0, space.Tabs.Count - 1);
            await ActivateTabAsync(space.Tabs[idx]);
        }
        QueueSave();
    }

    private void UpdateSpaceVisuals()
    {
        SpaceStripe.Background = _current?.AccentBrush ?? (Brush)FindResource("AccentBrush");
        SpaceHeaderName.Text = _current?.Name ?? "Space";
        SpaceHeaderDot.Fill = _current?.AccentBrush ?? (Brush)FindResource("AccentBrush");
        SpacePopoverTitle.Text = _current != null ? $"{_current.Name} colour" : "Space colour";
        ApplyTheme();
        UpdateToolbarState();
    }

    private void ToggleSpaceColorPopover()
    {
        SpaceEditPopover.Visibility = Visibility.Collapsed;
        SpacePopoverTitle.Text = _current != null ? $"{_current.Name} colour" : "Space colour";
        if (SpaceColorPopover.Visibility == Visibility.Visible)
        {
            SpaceColorPopover.Visibility = Visibility.Collapsed;
        }
        else
        {
            SpaceColorPopover.Visibility = Visibility.Visible;
            AnimatePopIn(SpaceColorPopover, slideY: 10, slideX: 0, ms: 160);
        }
    }

    private void OpenSpaceEditPopover(SpaceInfo? space)
    {
        SpaceColorPopover.Visibility = Visibility.Collapsed;
        _editingSpace = space;
        if (space is null)
        {
            SpaceEditTitle.Text = "New Space";
            SpaceEditSaveBtn.Content = "Create";
            SpaceNameEditBox.Text = $"Space {_spaces.Count + 1}";
        }
        else
        {
            SpaceEditTitle.Text = $"Rename {space.Name}";
            SpaceEditSaveBtn.Content = "Save";
            SpaceNameEditBox.Text = space.Name;
        }
        SpaceEditPopover.Visibility = Visibility.Visible;
        AnimatePopIn(SpaceEditPopover, slideY: 10, slideX: 0, ms: 160);
        FocusLater(SpaceNameEditBox);
        Dispatcher.BeginInvoke(() => SpaceNameEditBox.SelectAll(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private async Task CommitSpaceEditAsync()
    {
        string name = SpaceNameEditBox.Text.Trim();
        if (string.IsNullOrEmpty(name)) return;
        SpaceEditPopover.Visibility = Visibility.Collapsed;

        if (_editingSpace is null)
        {
            string hex = SpacePalette[_spaces.Count % SpacePalette.Length];
            var newSpace = new SpaceInfo { Name = name, ColorHex = hex };
            _spaces.Add(newSpace);
            CloseOverlays();
            await SwitchSpaceAsync(newSpace, 1);
            ShowToast($"Created Space \"{name}\"");
        }
        else
        {
            _editingSpace.Name = name;
            if (_editingSpace == _current)
            {
                _settings.ActiveSpace = name;
                UpdateSpaceVisuals();
            }
            QueueSave();
        }
    }

    private void SpaceContextRename_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SpaceInfo sp)
            OpenSpaceEditPopover(sp);
    }

    private async void SpaceContextColor_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SpaceInfo sp)
        {
            if (sp != _current) await SwitchSpaceAsync(sp);
            SpaceColorPopover.Visibility = Visibility.Visible;
            AnimatePopIn(SpaceColorPopover, slideY: 10, slideX: 0, ms: 160);
        }
    }

    private async void SpaceContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SpaceInfo sp) return;
        if (_spaces.Count <= 1)
        {
            ShowToast("At least one Space is required");
            return;
        }

        int idx = _spaces.IndexOf(sp);
        foreach (var t in sp.Tabs.ToList())
        {
            if (t == _mediaTab) OnMediaTabClosed();
            PrimaryHost.Children.Remove(t.View);
            t.Closed = true; KillView(t.View);
        }
        _spaces.Remove(sp);

        if (_current == sp)
        {
            var next = _spaces[Math.Clamp(idx, 0, _spaces.Count - 1)];
            await SwitchSpaceAsync(next, -1);
        }
        QueueSave();
    }

    private void SpaceSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string hex || _current is null) return;
        _current.ColorHex = hex;
        _settings.TintWindowWithSpace = true;

        bool isDarkSwatch = string.Equals(hex, "#23252A", StringComparison.OrdinalIgnoreCase);
        _loadingUi = true;
        if (isDarkSwatch)
        {
            _settings.ThemePreset = "Search Dark";
            _settings.PrimaryColor = "#1C1C1C";
            _settings.SecondaryColor = "#23252A";
            _settings.AccentColor = "#F2F2F2";
            _settings.UseGradient = false;
        }
        else if (Luma(ParseColor(_settings.PrimaryColor, Colors.White)) <= 0.55)
        {
            _settings.ThemePreset = "Search Light";
            _settings.PrimaryColor = "#FFFFFF";
            _settings.SecondaryColor = hex;
            _settings.AccentColor = "#171717";
            _settings.UseGradient = false;
        }
        else
        {
            _settings.SecondaryColor = hex;
        }
        TintWindowWithSpaceCheck.IsChecked = true;
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        PrimaryColorBox.Text = _settings.PrimaryColor;
        SecondaryColorBox.Text = _settings.SecondaryColor;
        AccentColorBox.Text = _settings.AccentColor;
        TextColorBox.Text = _settings.TextColor;
        UseGradientCheck.IsChecked = _settings.UseGradient;
        _loadingUi = false;

        SpaceColorPopover.Visibility = Visibility.Collapsed;
        ApplyTheme();
        QueueSave();
    }

    // ---------------------------------------------------------------- tabs

    public async Task<BrowserTab> AddTabAsync(string? url, string? spaceName = null, bool activate = true, bool isPrivate = false)
    {
        var space = _spaces.FirstOrDefault(s => s.Name == spaceName) ?? _current ?? _spaces[0];
        bool blank = string.IsNullOrWhiteSpace(url);
        string target = blank ? "" : url!;
        var tab = new BrowserTab(target, space.Name, isPrivate);
        space.Tabs.Add(tab);

        if (activate && space == _current)
        {
            await ActivateTabAsync(tab);
            if (blank && _ready) ShowStartPage();
        }

        QueueSave();
        return tab;
    }

    private async Task ActivateTabAsync(BrowserTab tab)
    {
        if (_pageFullscreen && tab != _active) SetPageFullscreen(false);
        var previous = _active;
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
        UpdateMediaControllerUi();   // the media card is only for tabs you are NOT looking at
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

        // the start page belongs to blank tabs only
        if (_ready)
        {
            if (string.IsNullOrEmpty(tab.Url)) ShowStartPage(); else CloseOverlays();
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
            RecordHistory(tab.Title, tab.Url);
        }
        QueueSave();
    }

    private void SetAddressText(string? url)
    {
        string text = url ?? "";
        AddressBox.Text = text;
        CompactAddressBox.Text = text;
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
        IconBackBtn.IsEnabled = back;
        IconForwardBtn.IsEnabled = fwd;
        IconReloadBtn.IsEnabled = hasPage;
        if (_topBackBtn != null) _topBackBtn.IsEnabled = back;
        if (_topForwardBtn != null) _topForwardBtn.IsEnabled = fwd;
        if (_topReloadBtn != null) _topReloadBtn.IsEnabled = hasPage;
    }

    private void UpdateLoadingIndicator()
    {
        LoadingBar.Visibility = _active?.IsLoading == true ? Visibility.Visible : Visibility.Collapsed;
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
            if (tab == _mediaTab) UpdateMediaControllerUi();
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
            if (tab == _mediaTab) UpdateMediaControllerUi();
            QueueSave();
        };
        core.NavigationCompleted += async (s, e) =>
        {
            tab.IsLoading = false;
            if (tab == _active)
            {
                UpdateLoadingIndicator();
                UpdateNavButtons();
                RecordHistory(tab.Title, tab.Url);
            }
            try { await OnNavigationCompletedAsync(tab); } catch { }
            if (tab.Volume < 0.999) _ = ApplyTabVolumeAsync(tab);   // MainWindow.TabVolume.cs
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
            if (tab == _mediaTab) UpdateMediaControllerUi();
        };
        core.FaviconChanged += async (s, e) =>
        {
            try { await UpdateFaviconAsync(tab); } catch { }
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

        PushClosedTabUrl(tab.Url);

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

    // ---------------------------------------------------------------- overlays & toast

    private void ShowOverlay(Border overlay)
    {
        bool settingsAlreadyOpen = ReferenceEquals(overlay, SettingsOverlay) && SettingsOverlay.Visibility == Visibility.Visible;
        if (!settingsAlreadyOpen)
        {
            _backdropSeq++;
            if (ReferenceEquals(overlay, SettingsOverlay) && CanSnapshotBackdrop())
            {
                _ = ShowSettingsWithBackdropAsync(overlay);   // MainWindow.SettingsBackdrop.cs: snapshot the page first, then ShowOverlayCore
                return;
            }
            ResetSettingsBackdrop();
        }
        ShowOverlayCore(overlay);
    }

    private void ShowOverlayCore(Border overlay)
    {
        SpaceColorPopover.Visibility = Visibility.Collapsed;
        SpaceEditPopover.Visibility = Visibility.Collapsed;
        foreach (var o in Overlays) o.Visibility = o == overlay ? Visibility.Visible : Visibility.Collapsed;
        HideWebViewWhileOverlay(); // WebView2 is an HWND: it must be hidden for WPF overlays to show
        AnimatePopIn(overlay, slideY: 8, slideX: 0, ms: 160);
    }

    private static void AnimatePopIn(UIElement element, double slideY = 8, double slideX = 0, int ms = 160, double fromOpacity = 0.25)
    {
        var dur = TimeSpan.FromMilliseconds(ms);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var opAnim = new DoubleAnimation(fromOpacity, 1.0, dur) { EasingFunction = ease };
        element.BeginAnimation(OpacityProperty, opAnim);

        if (element.RenderTransform is TranslateTransform tt)
        {
            if (Math.Abs(slideY) > 0.1)
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(slideY, 0, dur) { EasingFunction = ease });
            if (Math.Abs(slideX) > 0.1)
                tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slideX, 0, dur) { EasingFunction = ease });
        }
    }

    private void CloseOverlays()
    {
        bool settingsWasOpen = SettingsOverlay.Visibility == Visibility.Visible;
        _backdropSeq++;   // cancels a Settings open that is still taking its snapshot
        foreach (var o in Overlays) o.Visibility = Visibility.Collapsed;
        WebArea.Visibility = Visibility.Visible;
        if (_active != null) _active.View.Visibility = Visibility.Visible;
        ClosePeekView();
        if (_settingsBackdropOn) ResetSettingsBackdrop();
        if (settingsWasOpen) NudgeWebViewRepaint();
    }

    private bool AnyOverlayOpen() => Overlays.Any(o => o.Visibility == Visibility.Visible);

    private void ShowToast(string message, Action? undoAction = null, string actionLabel = "Undo", double seconds = 4.5)
    {
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        ToastText.Text = message;
        ToastUndoButton.Content = actionLabel;
        _toastUndoAction = undoAction;
        ToastUndoButton.Visibility = undoAction != null ? Visibility.Visible : Visibility.Collapsed;
        ToastPill.Visibility = Visibility.Visible;
        _toastTimer.Start();
    }

    // ---------------------------------------------------------------- theme & settings UI

    private static Color ParseColor(string? text, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
                return (Color)ColorConverter.ConvertFromString(text.Trim())!;
        }
        catch
        {
            // use fallback
        }
        return fallback;
    }

    private static string NormalizeColor(string? text, string fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                var c = (Color)ColorConverter.ConvertFromString(text.Trim())!;
                return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }
        }
        catch
        {
            // keep previous value
        }
        return fallback;
    }

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static Color BlendColor(Color a, Color b, double amountB)
    {
        double t = Math.Clamp(amountB, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    private void ApplyTheme()
    {
        StoreThemeInCurrentSpace();   // every theme edit lands here, so the active Space always holds its own copy
        var p = ParseColor(_settings.PrimaryColor, Color.FromRgb(0xF5, 0xF5, 0xF4));
        var s = ParseColor(_settings.SecondaryColor, Color.FromRgb(0xDF, 0xE8, 0xF5));
        var a = ParseColor(_settings.AccentColor, Color.FromRgb(0x17, 0x17, 0x17));
        // colour dots (MainWindow.GradientStops.cs): the person's own colours are used as chosen, no Space tint on top
        var stopColors = ThemeStopColors();
        bool stopsMode = _settings.UseGradient && stopColors.Count > 0;
        bool multiStops = stopsMode && stopColors.Count >= 3;
        if (multiStops) { p = AverageColor(stopColors); s = p; }   // light/dark decisions follow the mix of all dots
        bool lightPrimary = Luma(p) > 0.55;

        // Determine shell tint (either active Space pastel tint or theme secondary)
        Color shellCol = s;
        if (_settings.TintWindowWithSpace && _current != null && !_settings.UseGradient)
        {
            var spCol = _current.DotColor;
            if (!lightPrimary && Luma(spCol) > 0.55)
                shellCol = BlendColor(s, spCol, 0.16);
            else if (lightPrimary && Luma(spCol) <= 0.45)
                shellCol = spCol;
            else
                shellCol = spCol;
        }

        // Gradient + tint: blend the Space colour into both stops, so neither end of the window stays plain white.
        Color gp = p, gs = s;
        if (_settings.TintWindowWithSpace && _current != null && _settings.UseGradient && !stopsMode)
        {
            double amount = lightPrimary ? 0.55 : 0.25;
            gp = BlendColor(p, _current.DotColor, amount);
            gs = BlendColor(s, _current.DotColor, amount);
            shellCol = gs;
        }

        bool lightShell = Luma(shellCol) > 0.52;
        bool veryLightShell = Luma(shellCol) > 0.82;
        var text = lightShell ? Color.FromRgb(0x14, 0x14, 0x16) : Color.FromRgb(0xF2, 0xF2, 0xF2);
        var subtle = lightShell ? Color.FromRgb(0x45, 0x45, 0x4A) : Color.FromRgb(0xB4, 0xB4, 0xBC);
        var card = lightPrimary ? Color.FromRgb(0xFA, 0xFA, 0xFB) : Color.FromRgb(0x23, 0x25, 0x2A);
        var activeTab = veryLightShell
            ? Colors.White
            : (lightShell ? Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
        var accentText = Luma(a) > 0.55 ? Color.FromRgb(0x14, 0x14, 0x16) : Colors.White;

        Brush primary = multiStops
            ? MultiStopBrush(stopColors, _settings.GradientAngle, 0xFF)
            : _settings.UseGradient
                ? new LinearGradientBrush(p, s, _settings.GradientAngle)
                : new SolidColorBrush(p);
        _shellIsDark = !lightShell;   // read by ApplyGlassBackdrop (Mica dark-mode flag)
        Color effectiveShell = GlassOn
            ? Color.FromArgb(0xC8, shellCol.R, shellCol.G, shellCol.B)
            : shellCol;
        // Gradient shell: with Glass on, both stops get the same 0xC8 alpha as the solid shell, so Mica shows through the gradient.
        Color shellP = GlassOn ? Color.FromArgb(0xC8, gp.R, gp.G, gp.B) : gp;
        Color shellS = GlassOn ? Color.FromArgb(0xC8, gs.R, gs.G, gs.B) : gs;
        Brush shell = multiStops
            ? MultiStopBrush(stopColors, _settings.GradientAngle, GlassOn ? (byte)0xC8 : (byte)0xFF)
            : _settings.UseGradient
                ? new LinearGradientBrush(shellP, shellS, _settings.GradientAngle)
                : new SolidColorBrush(effectiveShell);

        var res = Application.Current.Resources;
        res["PrimaryBrush"] = primary;
        res["SecondaryBrush"] = new SolidColorBrush(s);
        if (_ready && !_snapTheme && !_settings.UseGradient && res["ShellBrush"] is SolidColorBrush existingShell && !existingShell.IsFrozen)
        {
            existingShell.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(effectiveShell, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }
        else
        {
            res["ShellBrush"] = shell;
        }
        res["SurfaceBrush"] = new SolidColorBrush(lightPrimary ? Colors.White : Color.FromRgb(0x1D, 0x1D, 0x1D));
        res["CardBrush"] = new SolidColorBrush(card);
        res["ActiveTabBrush"] = new SolidColorBrush(activeTab);
        res["AccentBrush"] = new SolidColorBrush(a);
        res["AccentTextBrush"] = new SolidColorBrush(accentText);
        res["TextBrush"] = new SolidColorBrush(text);
        res["SubtleBrush"] = new SolidColorBrush(subtle);
        res["ControlBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x14, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x0E, 0, 0, 0) : Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
        res["ControlHoverBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x24, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x1E, 0, 0, 0) : Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)));
        res["BorderSubtleBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x28, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x18, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
        res["InputBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x0D, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x40, 0, 0, 0)));

        ApplySearchStyle();
        ApplyCustomTextColor();       // the person's own text colour (Settings > Themes) wins over the automatic one
        ApplyGlassBackdrop();         // dark flag + backdrop follow the final shell colour
        UpdateTopGearColor();         // gear ink follows the gradient corner behind it
        RefreshMembershipCards();     // cards (also the one in an open Settings window) take the new theme colours
        if (DiaGlowBorder.Effect is DropShadowEffect fx) fx.Color = lightPrimary ? Colors.Black : a;
    }

    private void LoadSettingsToUi()
    {
        _loadingUi = true;
        NewTabModeCombo.SelectedItem = _settings.NewTabMode;
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        PrimaryColorBox.Text = _settings.PrimaryColor;
        SecondaryColorBox.Text = _settings.SecondaryColor;
        AccentColorBox.Text = _settings.AccentColor;
        TextColorBox.Text = _settings.TextColor;
        UseGradientCheck.IsChecked = _settings.UseGradient;
        TintWindowWithSpaceCheck.IsChecked = _settings.TintWindowWithSpace;
        GlassWindowCheck.IsChecked = _settings.GlassWindow;
        UseLetterFaviconsCheck.IsChecked = _settings.UseLetterFavicons;
        UseLetterFavicons = _settings.UseLetterFavicons;
        IsolateSpacesCheck.IsChecked = _settings.IsolateSpaceProfiles;
        GeneralAutofillCheck.IsChecked = _settings.GeneralAutofillEnabled;
        DefaultHomeUrlBox.Text = string.IsNullOrWhiteSpace(_settings.DefaultHomeUrl) ? "https://www.ecosia.org" : _settings.DefaultHomeUrl;
        GradientAngleSlider.Value = _settings.GradientAngle;
        GradientAngleLabel.Text = $"{_settings.GradientAngle:0}°";
        ProfileModeInfoText.Text = _isolationActive
            ? "Per-Space profile isolation is active (separate data folder per Space)."
            : "Shared profile mode is active.";
        _loadingUi = false;
        if (WheelTargetCombo?.ItemsSource != null) SyncWheelToTargetColor();
    }

    private void ThemePresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        string? name = ThemePresetCombo.SelectedItem as string;
        if (name is null) return;

        _settings.ThemePreset = name;
        if (_settings.GradientStops is { Count: > 0 })
        {
            _settings.GradientStops.Clear();   // choosing a preset replaces the colour dots
            foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();
        }
        if (Presets.TryGetValue(name, out var pr))
        {
            _settings.PrimaryColor = pr.P;
            _settings.SecondaryColor = pr.S;
            _settings.AccentColor = pr.A;
            _loadingUi = true;
            PrimaryColorBox.Text = pr.P;
            SecondaryColorBox.Text = pr.S;
            AccentColorBox.Text = pr.A;
            _loadingUi = false;
        }
        ApplyTheme();
        QueueSave();
    }

    private void CommitColors()
    {
        if (_loadingUi) return;
        string p = NormalizeColor(PrimaryColorBox.Text, _settings.PrimaryColor);
        string s = NormalizeColor(SecondaryColorBox.Text, _settings.SecondaryColor);
        string a = NormalizeColor(AccentColorBox.Text, _settings.AccentColor);
        if (p == _settings.PrimaryColor && s == _settings.SecondaryColor && a == _settings.AccentColor) return;

        _settings.PrimaryColor = p;
        _settings.SecondaryColor = s;
        _settings.AccentColor = a;
        _settings.ThemePreset = PresetAfterColorEdit();

        _loadingUi = true;
        PrimaryColorBox.Text = p;
        SecondaryColorBox.Text = s;
        AccentColorBox.Text = a;
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        _loadingUi = false;

        ApplyTheme();
        QueueSave();
    }

    // A Search preset keeps its look (text, controls, flat overlays) while the edited colours stay on the same light/dark side;
    // the window then follows the Primary box (ground) and the Accent box. Crossing to the other side, or any other preset, becomes Custom.
    private string PresetAfterColorEdit()
    {
        if (_settings.GradientStops is { Count: > 0 })
        {
            _settings.GradientStops.Clear();   // hex boxes / wheel take over from the colour dots
            foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();
        }
        bool light = Luma(ParseColor(_settings.PrimaryColor, Colors.White)) > 0.55;
        if (_settings.ThemePreset == "Search Light" && light) return "Search Light";
        if (_settings.ThemePreset == "Search Dark" && !light) return "Search Dark";
        return "Custom";
    }

    private void SettingsCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        bool wasIsolated = _settings.IsolateSpaceProfiles;

        _settings.UseGradient = UseGradientCheck.IsChecked == true;
        _settings.TintWindowWithSpace = TintWindowWithSpaceCheck.IsChecked == true;
        _settings.GlassWindow = GlassWindowCheck.IsChecked == true;
        if (_settings.GlassWindow && !MicaSupported)
        {
            // Windows 10 (and Windows 11 before build 22000) has no Mica: say so and put the box back.
            _settings.GlassWindow = false;
            _loadingUi = true;
            GlassWindowCheck.IsChecked = false;
            _loadingUi = false;
            ShowToast("Glass needs Windows 11. This Windows has no Mica backdrop", seconds: 5);
        }
        _settings.UseLetterFavicons = UseLetterFaviconsCheck.IsChecked == true;
        UseLetterFavicons = _settings.UseLetterFavicons;
        _settings.IsolateSpaceProfiles = IsolateSpacesCheck.IsChecked == true;
        _settings.GeneralAutofillEnabled = GeneralAutofillCheck.IsChecked == true;

        ApplyTheme();
        ApplyGlassBackdrop();
        UpdateToolbarState();
        QueueSave();

        if (wasIsolated != _settings.IsolateSpaceProfiles)
        {
            MessageBox.Show(this, "Profile isolation changes take effect the next time Lemnis starts.",
                "Lemnis", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ApplyLayoutState(bool animate = false)
    {
        bool sidebarOn = _settings.SidebarVisible;
        bool wide = _settings.WideSidebar;
        bool vertical = _settings.VerticalTabs;

        Sidebar.Visibility = sidebarOn ? Visibility.Visible : Visibility.Collapsed;
        GridLength targetWidth;
        if (!sidebarOn)
        {
            SidebarColumn.MinWidth = 0;
            SidebarColumn.MaxWidth = double.PositiveInfinity;
            targetWidth = new GridLength(0);
            SidebarSplitterCol.Width = new GridLength(0);
            SidebarSplitter.Visibility = Visibility.Collapsed;
        }
        else if (wide)
        {
            double w = Math.Clamp(_settings.SidebarWidth <= 0 ? 252 : _settings.SidebarWidth, 170, 460);
            SidebarColumn.MinWidth = 60;
            SidebarColumn.MaxWidth = 460;
            targetWidth = new GridLength(w);
            SidebarSplitterCol.Width = new GridLength(6);
            SidebarSplitter.Visibility = Visibility.Visible;
            Sidebar.Padding = new Thickness(10, 2, 4, 10);
        }
        else
        {
            SidebarColumn.MinWidth = 60;
            SidebarColumn.MaxWidth = 460;
            targetWidth = new GridLength(60);
            SidebarSplitterCol.Width = new GridLength(6);
            SidebarSplitter.Visibility = Visibility.Visible;
            Sidebar.Padding = new Thickness(8, 2, 2, 10);
        }

        if (animate && _ready && SidebarColumn.Width.IsAbsolute)
        {
            var anim = new GridLengthAnimation
            {
                From = SidebarColumn.Width,
                To = targetWidth,
                Duration = TimeSpan.FromMilliseconds(190),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            anim.Completed += (_, _) => SidebarColumn.Width = targetWidth;
            SidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, anim);
        }
        else
        {
            SidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, null);
            SidebarColumn.Width = targetWidth;
        }

        SidebarWidePanel.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        SidebarIconsPanel.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;

        HorizontalTabBar.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        SidebarTabsPanel.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;

        // Nav arrows sit in top strip except when in Icons-Only mode (which has its own vertical nav stack)
        bool showTopNavArrows = !sidebarOn || wide || !vertical;
        TopNavArrows.Visibility = showTopNavArrows ? Visibility.Visible : Visibility.Collapsed;

        // Show compact address bar in top strip whenever sidebar's AddressBox is not visible (unless _topAddressBar is already shown)
        bool sidebarAddressVisible = sidebarOn && wide;
        bool hasTopAddressBar = _topAddressBar != null && vertical;
        CompactAddressHost.Visibility = !hasTopAddressBar && !sidebarAddressVisible && vertical ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Visibility = hasTopAddressBar || !vertical || (!sidebarAddressVisible && vertical) ? Visibility.Collapsed : Visibility.Visible;
        if (IconBackBtn.Parent is FrameworkElement iconNavStack)
            iconNavStack.Visibility = hasTopAddressBar ? Visibility.Collapsed : Visibility.Visible;

        ViewportOuterFrame.Margin = sidebarOn ? new Thickness(0, 0, 10, 10) : new Thickness(10, 0, 10, 10);

        ApplySplitLayout();
        UpdateToolbarState();
        ApplySearchStyle();
    }

    private void ToggleSidebar()
    {
        _settings.SidebarVisible = !_settings.SidebarVisible;
        ApplyLayoutState(animate: true);
        QueueSave();
    }

    private void UpdateBadge()
    {
        int n = _active?.BlockedCount ?? 0;
        Badge.Visibility = _settings.AdsEnabled && n > 0 ? Visibility.Visible : Visibility.Collapsed;
        BadgeText.Text = n > 99 ? "99+" : n.ToString();
    }

    private void UpdateToolbarState()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        bool ads = _settings.AdsEnabled;
        AdIcon.Text = ads ? "🛡" : "⚠";
        AdLabel.Text = ads ? "Ads blocked" : "Ads allowed";
        UpdateBadge();

        bool paused = host.Length > 0 && _settings.PausedAdSites.Contains(host);
        PauseIcon.Text = paused ? "▶" : "⏸";
        PauseLabel.Text = paused ? "Resume on site" : "Pause on site";

        bool dark = host.Length > 0 && _settings.DarkSites.Contains(host);
        DarkIcon.Text = dark ? "☀" : "🌙";
        DarkLabel.Text = dark ? "Dark: on" : "Dark: off";
        QuickDarkIcon.Text = dark ? "☀" : "☾";
        UpdateDarkModeDockButton(dark);

        bool keep = host.Length > 0 && _settings.KeepAwakeSites.Contains(host);
        KeepAwakeLabel.Text = keep ? "Keep awake: on" : "Keep awake: off";

        SplitViewLabel.Text = SplitLabelText();
        TabLayoutLabel.Text = _settings.VerticalTabs ? "Tabs: side" : "Tabs: top";
        SidebarSplitLabel.Text = _settings.WideSidebar ? "Sidebar: wide" : "Sidebar: icons";

        string profile = _isolationActive
            ? "Isolated · " + (_current?.Name ?? "")
            : (_current?.Name ?? "Default") + " · Shared profile";
        if (_isolationActive != _settings.IsolateSpaceProfiles) profile += " (restart to apply)";
        ProfileModeText.Text = profile;
    }

    // ---------------------------------------------------------------- persistence

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        if (!_isPrimaryOwner)
        {
            // Keep this window's current space pins synced back to settings even from extra windows
            try
            {
                SyncPinsToCurrentSpace();
                if (_current != null)
                {
                    var match = _settings.Spaces.FirstOrDefault(s => s.Name == _current.Name);
                    if (match != null) match.Pins = _pins.ToList();
                }
                _settings.Pins = _pins.ToList();
                _settings.Save();
            }
            catch { }
            return;
        }
        try
        {
            foreach (var sp in _spaces)
            {
                if (!_settings.ContinueWhereLeftOff) sp.SavedTabs = new();   // fresh start: open tabs are not kept on disk
                else if (sp.Tabs.Count > 0)   // a Space not opened yet this session keeps its saved tabs
                    sp.SavedTabs = sp.Tabs.Where(t => !t.IsPrivate && !string.IsNullOrWhiteSpace(t.Url))
                        .Select(t => new TabState { Url = t.Url, Title = t.Title, GroupName = t.GroupName, GroupColor = t.GroupColor, GroupCollapsed = t.GroupCollapsed }).ToList();
            }
            SyncPinsToCurrentSpace();
            _settings.Spaces = _spaces.ToList();
            _settings.Pins = _pins.ToList();
            _settings.Save();
        }
        catch
        {
            // saving is best-effort
        }
    }

    private bool _updatingWheel;

    private void InitColorWheelAndSettings()
    {
        BuildColorWheelBitmap();
        WheelTargetCombo.ItemsSource = new[]
        {
            "Gradient Start (Primary)",
            "Gradient End (Secondary)",
            "Accent Color"
        };
        WheelTargetCombo.SelectedIndex = 1;

        NavGeneralRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavAppearanceRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavCssRadio.Checked += (_, _) => { LoadCssSection(); UpdateSettingsSectionVisibility(); };
        NavPrivacyRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavLayoutRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavHistoryRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        UpdateSettingsSectionVisibility();

        DefaultHomeUrlBox.TextChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.DefaultHomeUrl = DefaultHomeUrlBox.Text.Trim();
            QueueSave();
        };

        SettingsResetDefaultsButton.Click += (_, _) =>
        {
            var def = new BrowserSettings();
            _settings.ThemePreset = def.ThemePreset;
            _settings.PrimaryColor = def.PrimaryColor;
            _settings.SecondaryColor = def.SecondaryColor;
            _settings.AccentColor = def.AccentColor;
            _settings.UseGradient = def.UseGradient;
            _settings.GradientAngle = def.GradientAngle;
            _settings.GradientStops.Clear();
            foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();
            _settings.TintWindowWithSpace = def.TintWindowWithSpace;
            _settings.UseLetterFavicons = def.UseLetterFavicons;
            UseLetterFavicons = _settings.UseLetterFavicons;
            _settings.GlassWindow = def.GlassWindow;
            _settings.NewTabWallpaperUrl = def.NewTabWallpaperUrl;
            _settings.NewTabWallpaperColor = def.NewTabWallpaperColor;
            _settings.DefaultHomeUrl = def.DefaultHomeUrl;
            _settings.NewTabMode = def.NewTabMode;
            LoadSettingsToUi();
            ApplyTheme();
            ApplyNewTabWallpaper();   // clears the wallpaper brush and the Clear buttons
            ApplyGlassBackdrop();     // removes Mica, transparent composition target and extended frame
            QueueSave();
        };

        ColorWheelImage.MouseLeftButtonDown += (s, e) =>
        {
            ColorWheelImage.CaptureMouse();
            PickColorFromWheelPoint(e.GetPosition(ColorWheelImage));
        };
        ColorWheelImage.MouseMove += (s, e) =>
        {
            if (ColorWheelImage.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                PickColorFromWheelPoint(e.GetPosition(ColorWheelImage));
        };
        ColorWheelImage.MouseLeftButtonUp += (_, _) =>
        {
            if (ColorWheelImage.IsMouseCaptured) ColorWheelImage.ReleaseMouseCapture();
        };

        WheelBrightnessSlider.ValueChanged += (_, _) =>
        {
            if (_updatingWheel || _loadingUi) return;
            BuildColorWheelBitmap();
            ApplyActiveWheelColorToTarget();
        };

        WheelTargetCombo.SelectionChanged += (_, _) =>
        {
            if (_updatingWheel || _loadingUi) return;
            SyncWheelToTargetColor();
        };

        GradientAngleSlider.ValueChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.GradientAngle = GradientAngleSlider.Value;
            GradientAngleLabel.Text = $"{_settings.GradientAngle:0}°";
            ApplyTheme();
            QueueSave();
        };
    }

    private void UpdateSettingsSectionVisibility()
    {
        if (SettingsGeneralSection is null) return;
        SettingsGeneralSection.Visibility = NavGeneralRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsAppearanceSection.Visibility = NavAppearanceRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsCssSection.Visibility = NavCssRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPrivacySection.Visibility = NavPrivacyRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsLayoutSection.Visibility = NavLayoutRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsHistorySection.Visibility = NavHistoryRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildColorWheelBitmap()
    {
        const int size = 180;
        double radius = size / 2.0;
        double val = WheelBrightnessSlider?.Value ?? 0.75;
        var wb = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
        byte[] pixels = new byte[size * size * 4];

        for (int y = 0; y < size; y++)
        {
            double dy = y + 0.5 - radius;
            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - radius;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                int idx = (y * size + x) * 4;
                if (dist <= radius)
                {
                    double sat = dist / radius;
                    double angleDeg = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360.0) % 360.0;
                    var col = HsvToColor(angleDeg, sat, val);
                    pixels[idx + 0] = col.B;
                    pixels[idx + 1] = col.G;
                    pixels[idx + 2] = col.R;
                    pixels[idx + 3] = 255;
                }
                else
                {
                    pixels[idx + 0] = 0;
                    pixels[idx + 1] = 0;
                    pixels[idx + 2] = 0;
                    pixels[idx + 3] = 0;
                }
            }
        }

        wb.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
        wb.Freeze();
        ColorWheelImage.Source = wb;
    }

    private void PickColorFromWheelPoint(Point pt)
    {
        const double size = 180.0;
        double radius = size / 2.0;
        double dx = pt.X - radius;
        double dy = pt.Y - radius;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist > radius)
        {
            dx = dx * radius / dist;
            dy = dy * radius / dist;
            dist = radius;
        }

        double sat = Math.Clamp(dist / radius, 0.0, 1.0);
        double hue = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360.0) % 360.0;
        double val = WheelBrightnessSlider.Value;
        Color picked = HsvToColor(hue, sat, val);
        string hex = $"#{picked.R:X2}{picked.G:X2}{picked.B:X2}";

        PositionWheelMarker(radius + dx, radius + dy);
        WheelSwatchBorder.Background = new SolidColorBrush(picked);
        WheelHexLabel.Text = hex;

        _loadingUi = true;
        int targetIdx = WheelTargetCombo.SelectedIndex;
        if (targetIdx == 0)
        {
            PrimaryColorBox.Text = hex;
            _settings.PrimaryColor = hex;
        }
        else if (targetIdx == 2)
        {
            AccentColorBox.Text = hex;
            _settings.AccentColor = hex;
        }
        else
        {
            SecondaryColorBox.Text = hex;
            _settings.SecondaryColor = hex;
            if (_current != null && _settings.TintWindowWithSpace)
                _current.ColorHex = hex;
            if (!_settings.UseGradient)
            {
                _settings.UseGradient = true;
                UseGradientCheck.IsChecked = true;
            }
        }
        _settings.ThemePreset = PresetAfterColorEdit();
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        _loadingUi = false;

        ApplyTheme();
        QueueSave();
    }

    private void ApplyActiveWheelColorToTarget()
    {
        string hex = WheelHexLabel.Text;
        if (string.IsNullOrWhiteSpace(hex) || !hex.StartsWith("#")) return;
        _loadingUi = true;
        int targetIdx = WheelTargetCombo.SelectedIndex;
        if (targetIdx == 0) { PrimaryColorBox.Text = hex; _settings.PrimaryColor = hex; }
        else if (targetIdx == 2) { AccentColorBox.Text = hex; _settings.AccentColor = hex; }
        else
        {
            SecondaryColorBox.Text = hex;
            _settings.SecondaryColor = hex;
            if (_current != null && _settings.TintWindowWithSpace) _current.ColorHex = hex;
        }
        _settings.ThemePreset = PresetAfterColorEdit();
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        _loadingUi = false;
        ApplyTheme();
        QueueSave();
    }

    private void SyncWheelToTargetColor()
    {
        int targetIdx = WheelTargetCombo.SelectedIndex;
        string hex = targetIdx == 0 ? _settings.PrimaryColor
                   : targetIdx == 2 ? _settings.AccentColor
                   : _settings.SecondaryColor;
        Color c = ParseColor(hex, Color.FromRgb(0xDF, 0xE8, 0xF5));
        WheelSwatchBorder.Background = new SolidColorBrush(c);
        WheelHexLabel.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        ColorToHsv(c, out double h, out double s, out double v);
        _updatingWheel = true;
        WheelBrightnessSlider.Value = Math.Clamp(v, 0.08, 1.0);
        BuildColorWheelBitmap();
        _updatingWheel = false;

        double radius = 90.0;
        double rad = h * Math.PI / 180.0;
        double dist = s * radius;
        PositionWheelMarker(radius + Math.Cos(rad) * dist, radius + Math.Sin(rad) * dist);
    }

    private void PositionWheelMarker(double x, double y)
    {
        Canvas.SetLeft(ColorWheelMarker, x - ColorWheelMarker.Width / 2.0);
        Canvas.SetTop(ColorWheelMarker, y - ColorWheelMarker.Height / 2.0);
    }

    private static Color HsvToColor(double h, double s, double v)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        v = Math.Clamp(v, 0.0, 1.0);
        double c = v * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = v - c;
        double r1 = 0, g1 = 0, b1 = 0;
        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }
        return Color.FromRgb(
            (byte)Math.Round((r1 + m) * 255.0),
            (byte)Math.Round((g1 + m) * 255.0),
            (byte)Math.Round((b1 + m) * 255.0));
    }

    private static void ColorToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        v = max;
        s = max <= 0.0001 ? 0.0 : delta / max;
        if (delta <= 0.0001) h = 0.0;
        else if (max == r) h = 60.0 * (((g - b) / delta) % 6.0);
        else if (max == g) h = 60.0 * (((b - r) / delta) + 2.0);
        else h = 60.0 * (((r - g) / delta) + 4.0);
        if (h < 0) h += 360.0;
    }

    private void WireExtendedSettingsControls()
    {
        if (DefaultSearchCombo is null) return;
        _loadingUi = true;
        DefaultSearchCombo.ItemsSource = new[] { "Ecosia", "Google", "Bing", "Custom" };
        string curTmpl = _settings.DefaultSearchTemplate ?? "";
        DefaultSearchCombo.SelectedItem =
            (!string.IsNullOrWhiteSpace(_settings.CustomSearchUrl) && curTmpl == _settings.CustomSearchUrl)
            ? "Custom"
            : curTmpl.Contains("google.com") ? "Google"
            : curTmpl.Contains("bing.com") ? "Bing"
            : "Ecosia";

        CustomSearchUrlBox.Text = _settings.CustomSearchUrl ?? "";
        TryHttpsFirstCheck.IsChecked = _settings.TryHttpsFirst;
        HttpsOnlyCheck.IsChecked = _settings.HttpsOnly;
        PreventCrossSiteTrackingCheck.IsChecked = _settings.PreventCrossSiteTracking;
        PopupsInSmallWindowCheck.IsChecked = _settings.PopupsInSmallWindow;
        HoldSwipeForHistoryCheck.IsChecked = _settings.HoldSwipeForHistory;
        SwipeNavigationCheck.IsChecked = _settings.SwipeNavigation;
        SpellCheckCheck.IsChecked = _settings.SpellCheck;
        ContinueCheck.IsChecked = _settings.ContinueWhereLeftOff;

        int sleepMin = Math.Clamp(_settings.AutoSuspendMinutes <= 0 ? 10 : _settings.AutoSuspendMinutes, 1, 60);
        IdleSleepMinutesSlider.Value = sleepMin;
        IdleSleepMinutesLabel.Text = $"Sleep inactive background tabs after {sleepMin} min";
        int discardMin = Math.Clamp(_settings.AutoDiscardMinutes, 0, 120);
        DiscardMinutesSlider.Value = discardMin;
        DiscardMinutesLabel.Text = discardMin == 0 ? "Unloading idle tabs is off" : $"Unload idle background tabs from memory after {discardMin} min";
        _loadingUi = false;

        DefaultSearchCombo.SelectionChanged += (_, _) =>
        {
            if (_loadingUi) return;
            string choice = DefaultSearchCombo.SelectedItem as string ?? "Ecosia";
            if (choice == "Custom")
            {
                string custom = CustomSearchUrlBox.Text.Trim();
                if (!string.IsNullOrWhiteSpace(custom))
                {
                    if (!custom.Contains("{0}")) custom += (custom.Contains("?") ? "&q={0}" : "?q={0}");
                    _settings.CustomSearchUrl = custom;
                    _settings.DefaultSearchTemplate = custom;
                }
            }
            else
            {
                _settings.DefaultSearchTemplate = choice switch
                {
                    "Google" => "https://www.google.com/search?q={0}",
                    "Bing" => "https://www.bing.com/search?q={0}",
                    _ => "https://www.ecosia.org/search?q={0}"
                };
            }
            QueueSave();
        };

        CustomSearchUrlBox.TextChanged += (_, _) =>
        {
            if (_loadingUi) return;
            string custom = CustomSearchUrlBox.Text.Trim();
            _settings.CustomSearchUrl = custom;
            if (!string.IsNullOrWhiteSpace(custom) && DefaultSearchCombo.SelectedItem as string == "Custom")
            {
                if (!custom.Contains("{0}")) custom += (custom.Contains("?") ? "&q={0}" : "?q={0}");
                _settings.DefaultSearchTemplate = custom;
            }
            QueueSave();
        };

        TryHttpsFirstCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.TryHttpsFirst = TryHttpsFirstCheck.IsChecked == true;
            QueueSave();
        };

        HttpsOnlyCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.HttpsOnly = HttpsOnlyCheck.IsChecked == true;
            QueueSave();
        };

        PreventCrossSiteTrackingCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.PreventCrossSiteTracking = PreventCrossSiteTrackingCheck.IsChecked == true;
            _settings.AdsEnabled = _settings.PreventCrossSiteTracking;
            ApplyAdFilterToAllTabs();
            UpdateToolbarState();
            QueueSave();
        };


        PopupsInSmallWindowCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.PopupsInSmallWindow = PopupsInSmallWindowCheck.IsChecked == true;
            QueueSave();
        };

        HoldSwipeForHistoryCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.HoldSwipeForHistory = HoldSwipeForHistoryCheck.IsChecked == true;
            QueueSave();
        };

        ContinueCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.ContinueWhereLeftOff = ContinueCheck.IsChecked == true;
            QueueSave();
        };

        SpellCheckCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.SpellCheck = SpellCheckCheck.IsChecked == true;
            QueueSave();
            ShowToast("Spell check changes apply after you restart the browser");
        };

        SwipeNavigationCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.SwipeNavigation = SwipeNavigationCheck.IsChecked == true;
            QueueSave();
            ApplySwipeNavigationToAllTabs();
        };

        IdleSleepMinutesSlider.ValueChanged += (_, _) =>
        {
            if (_loadingUi) return;
            int m = (int)Math.Round(IdleSleepMinutesSlider.Value);
            _settings.AutoSuspendMinutes = m;
            IdleSleepMinutesLabel.Text = $"Sleep inactive background tabs after {m} min";
            QueueSave();
        };

        DiscardMinutesSlider.ValueChanged += (_, _) =>
        {
            if (_loadingUi) return;
            int m = (int)Math.Round(DiscardMinutesSlider.Value);
            _settings.AutoDiscardMinutes = m;
            DiscardMinutesLabel.Text = m == 0 ? "Unloading idle tabs is off" : $"Unload idle background tabs from memory after {m} min";
            QueueSave();
        };

        SettingsExportMdButton.Click += async (_, _) => await ExportPageMarkdownAsync();
        SettingsCapturePageButton.Click += async (_, _) => await CapturePageSnapshotAsync();
    }
}

public class GridLengthAnimation : AnimationTimeline
{
    public static readonly DependencyProperty FromProperty =
        DependencyProperty.Register(nameof(From), typeof(GridLength), typeof(GridLengthAnimation));
    public static readonly DependencyProperty ToProperty =
        DependencyProperty.Register(nameof(To), typeof(GridLength), typeof(GridLengthAnimation));
    public static readonly DependencyProperty EasingFunctionProperty =
        DependencyProperty.Register(nameof(EasingFunction), typeof(IEasingFunction), typeof(GridLengthAnimation));

    public GridLength From { get => (GridLength)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public GridLength To { get => (GridLength)GetValue(ToProperty); set => SetValue(ToProperty, value); }
    public IEasingFunction? EasingFunction { get => (IEasingFunction?)GetValue(EasingFunctionProperty); set => SetValue(EasingFunctionProperty, value); }

    public override Type TargetPropertyType => typeof(GridLength);

    protected override Freezable CreateInstanceCore() => new GridLengthAnimation();

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        double p = animationClock.CurrentProgress ?? 1.0;
        if (EasingFunction != null) p = EasingFunction.Ease(p);
        double from = From.IsAbsolute ? From.Value : ((GridLength)defaultOriginValue).Value;
        double to = To.IsAbsolute ? To.Value : ((GridLength)defaultDestinationValue).Value;
        return new GridLength(from + (to - from) * p, GridUnitType.Pixel);
    }
}

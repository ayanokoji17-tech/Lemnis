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
        WireTabHoverPreviews();   // MainWindow.TabPreviews.cs (hover card + middle-click close on tab lists)
        WireWindowSessionCapture(); // MainWindow.SessionGuard.cs (closed windows, session snapshots, clean-exit marker)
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

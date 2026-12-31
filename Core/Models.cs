using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

public static class UrlUtil
{
    public static string HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "http" || u.Scheme == "https"))
            return u.Host.ToLowerInvariant();
        return "";
    }

    public static string LetterFor(string? url)
    {
        string h = HostOf(url);
        if (h.Length == 0) return string.IsNullOrEmpty(url) || url == "about:blank" ? "·" : "?";
        if (h.StartsWith("www.")) h = h.Substring(4);
        return h.Length > 0 ? h[0].ToString().ToUpperInvariant() : "?";
    }

    /// <summary>Turns address-bar text into a URL, supporting site shortcuts (e.g. "g query"), direct hosts, and the configured search template.</summary>
    public static string? ResolveInput(
        string? text,
        string? searchTemplate = null,
        IReadOnlyDictionary<string, string>? siteShortcuts = null,
        bool tryHttpsFirst = true)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();

        int sp = text.IndexOf(' ');
        if (sp > 0)
        {
            string prefix = text.Substring(0, sp).Trim();
            string rest = text.Substring(sp + 1).Trim();
            if (rest.Length > 0 && siteShortcuts != null && siteShortcuts.TryGetValue(prefix, out var shortcutTmpl))
                return FormatSearchTemplate(shortcutTmpl, rest);
        }
        else if (siteShortcuts != null && siteShortcuts.TryGetValue(text, out var exactTmpl))
        {
            if (Uri.TryCreate(exactTmpl.Replace("{0}", ""), UriKind.Absolute, out var rootUri))
                return $"{rootUri.Scheme}://{rootUri.Authority}/";
        }

        if (text.StartsWith("lemnis://history", StringComparison.OrdinalIgnoreCase)) return "lemnis://history/";

        if (Uri.TryCreate(text, UriKind.Absolute, out var abs) &&
            (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps))
            return abs.AbsoluteUri;

        bool isLocal = text.StartsWith("localhost", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("127.0.0.1", StringComparison.OrdinalIgnoreCase);
        bool looksLikeHost = !text.Contains(' ') && (text.Contains('.') || isLocal);
        if (looksLikeHost)
        {
            string scheme = (isLocal || !tryHttpsFirst) ? "http://" : "https://";
            if (Uri.TryCreate(scheme + text, UriKind.Absolute, out var u2)) return u2.AbsoluteUri;
        }

        string tmpl = string.IsNullOrWhiteSpace(searchTemplate) ? "https://www.ecosia.org/search?q={0}" : searchTemplate;
        return FormatSearchTemplate(tmpl, text);
    }

    private static string FormatSearchTemplate(string tmpl, string query)
    {
        string encoded = Uri.EscapeDataString(query);
        if (tmpl.Contains("{0}")) return string.Format(tmpl, encoded);
        return tmpl + (tmpl.Contains('?') ? "&q=" : "?q=") + encoded;
    }
}

public class TabState
{
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public string GroupName { get; set; } = "";
    public string GroupColor { get; set; } = "";
    public bool GroupCollapsed { get; set; }
}

public class PinnedSite : INotifyPropertyChanged
{
    private static readonly HttpClient FaviconHttp = CreateFaviconClient();
    private ImageSource? _icon;
    private string _title = "";
    private string _url = "";
    private bool _isActive;
    private int _unreadCount;
    private BrowserTab? _liveTab;

    private static HttpClient CreateFaviconClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(6) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
        return c;
    }

    public string Url
    {
        get => _url;
        set
        {
            if (_url == value) return;
            _url = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Url)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Letter)));
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            if (_title == value) return;
            _title = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
        }
    }

    [JsonIgnore]
    public string Letter => UrlUtil.LetterFor(Url);

    [JsonIgnore]
    public BrowserTab? LiveTab
    {
        get => _liveTab;
        set
        {
            if (_liveTab == value) return;
            _liveTab = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(LiveTab)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsOpen)));
        }
    }

    [JsonIgnore]
    public bool IsOpen => _liveTab != null;

    [JsonIgnore]
    public bool IsActive
    {
        get => _isActive;
        set
        {
            if (_isActive == value) return;
            _isActive = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsActive)));
        }
    }

    [JsonIgnore]
    public int UnreadCount
    {
        get => _unreadCount;
        set
        {
            if (_unreadCount == value) return;
            _unreadCount = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnreadCount)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UnreadText)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasUnread)));
        }
    }

    [JsonIgnore]
    public bool HasUnread => _unreadCount > 0;

    [JsonIgnore]
    public string UnreadText => _unreadCount > 99 ? "99+" : _unreadCount.ToString();

    [JsonIgnore]
    public ImageSource? Icon
    {
        get => _icon;
        set
        {
            _icon = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Icon)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Loads the real favicon for the pinned host asynchronously via HttpClient; the letter fallback shows if all sources fail.</summary>
    public void LoadIcon()
    {
        string host = UrlUtil.HostOf(Url);
        if (host.Length == 0) return;
        _ = LoadIconAsync(host);
    }

    private async Task LoadIconAsync(string host)
    {
        var candidates = new List<string>
        {
            $"https://{host}/favicon.ico"
        };
        if (!host.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
            candidates.Add($"https://www.{host}/favicon.ico");

        foreach (string uri in candidates)
        {
            try
            {
                using var resp = await FaviconHttp.GetAsync(uri);
                if (!resp.IsSuccessStatusCode) continue;
                byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                if (bytes.Length < 64) continue;

                BitmapImage? decoded = null;
                try
                {
                    using var ms = new MemoryStream(bytes);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    if (bmp.PixelWidth > 0 && bmp.PixelHeight > 0)
                    {
                        bmp.Freeze();
                        decoded = bmp;
                    }
                }
                catch
                {
                    decoded = null;
                }

                if (decoded != null)
                {
                    var disp = Application.Current?.Dispatcher;
                    if (disp != null)
                        await disp.InvokeAsync(() => { if (Icon is null) Icon = decoded; });
                    else if (Icon is null)
                        Icon = decoded;
                    return;
                }
            }
            catch
            {
                // try next candidate
            }
        }
    }
}

/// <summary>The theme settings that belong to one Space (MainWindow.SpaceThemes.cs).</summary>
public class SpaceTheme
{
    public string ThemePreset { get; set; } = "Search Light";
    public string PrimaryColor { get; set; } = "#FFFFFF";
    public string SecondaryColor { get; set; } = "#DFE8F5";
    public string AccentColor { get; set; } = "#171717";
    public string TextColor { get; set; } = "";
    public bool UseGradient { get; set; }
    public List<string> GradientStops { get; set; } = new();
    public double GradientAngle { get; set; } = 45;
}

public class SpaceInfo : INotifyPropertyChanged
{
    public SpaceInfo()
    {
        Tabs.CollectionChanged += (_, _) => TabGroups.Refresh(this);   // MainWindow.TabGroups.cs
    }

    private string _name = "";
    private string _colorHex = "#DFE8F5";

    public string Name
    {
        get => _name;
        set
        {
            if (_name == value) return;
            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }

    public string ColorHex
    {
        get => _colorHex;
        set
        {
            if (_colorHex == value) return;
            _colorHex = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ColorHex)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AccentBrush)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DotColor)));
        }
    }

    /// <summary>This Space's own theme (0.14.112). null = not saved yet; it then starts from the theme in use.</summary>
    public SpaceTheme? Theme { get; set; }
    /// <summary>This Space's own pinned sites (0.14.115). null = saved by an older version; the old shared pins are then copied in once (MainWindow.SpacePins.cs).</summary>
    public List<PinnedSite>? Pins { get; set; }
    public int ActiveIndex { get; set; }
    public List<TabState> SavedTabs { get; set; } = new();

    [JsonIgnore]
    public ObservableCollection<BrowserTab> Tabs { get; } = new();

    [JsonIgnore]
    public Color DotColor
    {
        get
        {
            try { return (Color)ColorConverter.ConvertFromString(ColorHex)!; }
            catch { return Color.FromRgb(0xDF, 0xE8, 0xF5); }
        }
    }

    [JsonIgnore]
    public SolidColorBrush AccentBrush => new(DotColor);

    public event PropertyChangedEventHandler? PropertyChanged;

    public static List<SpaceInfo> Defaults() => new()
    {
        new SpaceInfo { Name = "Study", ColorHex = "#DFE8F5" },
        new SpaceInfo { Name = "Personal", ColorHex = "#F3E0E3" },
        new SpaceInfo { Name = "Work", ColorHex = "#DCEFDF" },
    };
}

public class BrowserSettings
{
    public int UiVersion { get; set; } = 3;
    public bool SetupCompleted { get; set; } = false;
    /// <summary>The password manager screen has been answered (MainWindow.PasswordManager.cs).</summary>
    public bool PasswordManagerChosen { get; set; }
    /// <summary>Picked extension that still has to be installed (e.g. offline); empty otherwise.</summary>
    public string PendingPasswordManagerId { get; set; } = "";
    public List<PinFolder> PinFolders { get; set; } = new();
    public Dictionary<string, double> PageZoomByHost { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> CustomCssByHost { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> TranslateLangByHost { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SiteShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["g"] = "https://www.google.com/search?q={0}",
        ["eco"] = "https://www.ecosia.org/search?q={0}",
        ["yt"] = "https://www.youtube.com/results?search_query={0}",
        ["w"] = "https://en.wikipedia.org/wiki/Special:Search?search={0}",
        ["gh"] = "https://github.com/search?q={0}"
    };
    public string DefaultSearchTemplate { get; set; } = "https://www.ecosia.org/search?q={0}";
    public string CustomSearchUrl { get; set; } = "";
    /// <summary>Own search engines (0.14.68); their @keywords are mirrored into SiteShortcuts.</summary>
    public List<SearchEngineEntry> SearchEngines { get; set; } = new();
    public string NewTabWallpaperUrl { get; set; } = "";
    public string NewTabWallpaperColor { get; set; } = "#F5F5F4";
    public bool TryHttpsFirst { get; set; } = true;
    /// <summary>Warn (C# dialog) before loading plain http:// sites; local/intranet hosts are exempt.</summary>
    public bool HttpsOnly { get; set; }
    public bool PreventCrossSiteTracking { get; set; } = true;
    /// <summary>"Off" | "Basic" | "Balanced" | "Strict" — WebView2 cross-site tracking prevention, independent of ad blocking (AdsEnabled).</summary>
    public string TrackingPreventionLevel { get; set; } = "Balanced";
    /// <summary>Show a screenshot/title preview card when hovering a tab in the tab strip.</summary>
    public bool TabHoverPreviews { get; set; } = true;
    /// <summary>Middle-click (or mouse wheel click) on a tab closes it.</summary>
    public bool MiddleClickCloseTab { get; set; } = true;
    /// <summary>Allow websites to show notifications (handled by Lemnis's own local notification prompts and toasts).</summary>
    public bool NotificationsEnabled { get; set; } = true;
    /// <summary>Do Not Disturb: suppress website notification pop-ups while still letting sites run.</summary>
    public bool NotificationsDoNotDisturb { get; set; } = false;
    /// <summary>Keep rotating backups of settings.json (settings.backup.json / settings.backup.prev.json) so corruption never wipes preferences.</summary>
    public bool AutoBackupSettings { get; set; } = true;
    public int ReaderFontSize { get; set; } = 19;
    public string ReaderFontFamily { get; set; } = "Georgia, serif";
    public string ReaderTheme { get; set; } = "Paper";
    public int ReaderWidth { get; set; } = 680;
    public bool FindMatchCase { get; set; }
    public bool FindWholeWord { get; set; }
    public bool FindHighlightAll { get; set; } = true;
    /// <summary>Offer to restore non-private tabs from the local session snapshot after an unexpected shutdown.</summary>
    public bool SessionCrashRestorePrompt { get; set; } = true;
    public bool ToolbarMuteButton { get; set; } = true;
    public bool DarkenLightPagesAuto { get; set; } = false;
    public int AutoSuspendMinutes { get; set; } = 2;
    /// <summary>Background tabs idle this many minutes are fully unloaded to free RAM (0 = off).</summary>
    public int AutoDiscardMinutes { get; set; } = 5;
    /// <summary>At most this many background tabs keep a live page; the longest-idle extras are unloaded.</summary>
    public int MaxLiveBackgroundTabs { get; set; } = 2;
    public bool AggressiveSleepMigrated { get; set; } = false;
    public bool LowRamMigrated { get; set; } = false;
    public bool PopupsInSmallWindow { get; set; } = false;
    public bool HoldSwipeForHistory { get; set; } = true;
    /// <summary>Two-finger horizontal swipe (touchpad) or touch swipe on a page goes back / forward.</summary>
    public bool SwipeNavigation { get; set; } = true;
    /// <summary>Red underlines + suggestions in text boxes (Windows spell checker). Engine switch: applies after a restart.</summary>
    public bool SpellCheck { get; set; } = true;
    /// <summary>Spell-check languages, comma list like "en-US, hi" (0.14.72). Empty = Windows language. Restart to apply.</summary>
    public string SpellLanguages { get; set; } = "";
    /// <summary>Phishing and malware protection (SmartScreen, CoreWebView2Settings.IsReputationCheckingRequired), 0.14.73. Default on.</summary>
    public bool PhishingProtection { get; set; } = true;
    /// <summary>Dark mode for all pages (engine feature WebContentsForceDark, restart), 0.14.80.</summary>
    public bool ForceDarkPages { get; set; } = false;
    /// <summary>Right-button mouse gestures inside pages (0.14.83), default off.</summary>
    public bool MouseGestures { get; set; } = false;
    /// <summary>Energy saver (0.14.84): "Off" | "When on battery" | "Always".</summary>
    public string EnergySaver { get; set; } = "Off";
    /// <summary>Homepage address for the Home button (0.14.85); empty = start page.</summary>
    public string HomePageUrl { get; set; } = "";
    /// <summary>Show the Home button next to Reload (0.14.85), default off.</summary>
    public bool ShowHomeButton { get; set; } = false;
    /// <summary>Show the microphone (voice search) button next to Home (0.14.86), default off.</summary>
    public bool ShowVoiceButton { get; set; } = false;
    /// <summary>Last used tab of the side panel (0.14.87): Bookmarks / Reading list / History.</summary>
    public string SidePanelTab { get; set; } = "Bookmarks";
    public string Notes { get; set; } = "";
    public bool CustomErrorPage { get; set; } = true;
    public Dictionary<string, SiteRule> SiteRules { get; set; } = new();
    public bool BlockImages { get; set; } = false;
    public bool ScanDownloads { get; set; } = true;
    public bool EditShots { get; set; } = true;
    public int ArchiveHours { get; set; } = 0;
    public List<ArchivedTab> ArchivedTabs { get; set; } = new();
    public bool LinkClipboard { get; set; } = false;
    public bool UnlockWithHello { get; set; } = true;
    /// <summary>Secure DNS: Off / Cloudflare / Google / Quad9 / Custom (engine switch, restart to apply).</summary>
    public string SecureDnsProvider { get; set; } = "Off";
    public string SecureDnsCustomUrl { get; set; } = "";
    /// <summary>Browser lock: "salt:hash" (PBKDF2-SHA256) of the PIN, "" = no lock.</summary>
    public string LockPinHash { get; set; } = "";
    public int LockAfterIdleMinutes { get; set; }
    /// <summary>false = every launch starts on one fresh new tab (default); true = reopen last session's tabs.</summary>
    public bool ContinueWhereLeftOff { get; set; }

    // ---- engine (see PROJECT_CONTEXT.md). Edit in %LOCALAPPDATA%\Lemnis\settings.json, restart to apply.
    /// <summary>Chrome extensions on (Chrome Web Store / Edge Add-ons installs). Needs a recent WebView2 runtime.</summary>
    public bool SearchStyle { get; set; } = true;
    public bool ExtensionsEnabled { get; set; } = true;
    /// <summary>Install uBlock Origin Lite automatically (built-in ad blocker). Turn off to use only the small internal list.</summary>
    public bool BakedUBlock { get; set; } = true;
    /// <summary>Set when the owner removes the built-in uBlock Origin Lite, so it is not reinstalled.</summary>
    public bool BakedUBlockRemoved { get; set; } = false;
    /// <summary>Speed first (0.14.48): skips RAM-saving switches and overrides the GPU blocklist. Uses more RAM. Restart to apply.</summary>
    public bool SpeedFirst { get; set; } = false;
    /// <summary>Memory-saving Chromium switches (process-per-site, renderer limit, no back/forward cache).</summary>
    public bool LowMemoryMode { get; set; } = true;
    /// <summary>Max renderer processes when LowMemoryMode is on (0 = no limit).</summary>
    public int RendererProcessLimit { get; set; } = 6;
    /// <summary>Adds --enable-low-end-device-mode: even less RAM, but scrolling/video can get choppier. Off by default.</summary>
    public bool ExtremeLowMemory { get; set; } = false;
    /// <summary>Extra raw Chromium switches appended to the engine command line (advanced).</summary>
    public string ExtraBrowserArguments { get; set; } = "";
    public DateTime LastExtensionUpdateCheck { get; set; } = DateTime.MinValue;
    /// <summary>Checks for updates on launch using the built-in feed or the custom URL below.</summary>
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Optional HTTPS update feed override. Empty uses the built-in Lemnis feed.</summary>
    public string UpdateFeedUrl { get; set; } = "";
    public DateTime LastUpdateCheck { get; set; } = DateTime.MinValue;
    public List<HistoryEntry> History { get; set; } = new();
    /// <summary>One HTTP(S) URL or domain (e.g. example.com, covers subdomains) per line; matching visits are excluded from history.</summary>
    public string HistoryExcludedUrls { get; set; } = "";
    /// <summary>Deleted on the history page: remembered so folder sync does not bring them back.</summary>
    public List<string> HistoryDeleted { get; set; } = new();
    public DateTime HistoryClearedAt { get; set; }
    public List<DownloadEntry> Downloads { get; set; } = new();
    public List<string> ClosedTabStack { get; set; } = new();
    /// <summary>Titles parallel to ClosedTabStack for the Recently Closed panel.</summary>
    public List<string> ClosedTabTitles { get; set; } = new();
    /// <summary>Recently closed browser windows (up to 10) for cross-restart "Reopen closed window".</summary>
    public List<ClosedWindowEntry> ClosedWindows { get; set; } = new();
    /// <summary>Non-private tabs of extra windows at the last snapshot, for multi-window session restore.</summary>
    public List<ClosedWindowEntry> SavedExtraWindows { get; set; } = new();
    /// <summary>Folder-sync deletion tombstones (item key -> UTC ticks) so deletions do not resurrect from another PC.</summary>
    public Dictionary<string, long> BookmarkTombstones { get; set; } = new();
    public Dictionary<string, long> ReadingListTombstones { get; set; } = new();
    public Dictionary<string, long> SessionTombstones { get; set; } = new();
    /// <summary>Item keys seen at the end of the last folder sync, so local removals made from any UI path are detected as deletions.</summary>
    public List<string> LastSyncBookmarkKeys { get; set; } = new();
    public List<string> LastSyncReadingKeys { get; set; } = new();
    public List<string> LastSyncSessionKeys { get; set; } = new();

    /// <summary>%LOCALAPPDATA%\Lemnis: the Default profile and the parent of named profiles (Users\Name), 0.14.59.
    /// The browser was called "Quiet Browser" before 0.14.120: its folder %LOCALAPPDATA%\QuietBrowser is moved here once.</summary>
    public static string BaseDataDir { get; } = ResolveBaseDataDir();

    private static string ResolveBaseDataDir()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string fresh = Path.Combine(local, "Lemnis");
        string old = Path.Combine(local, "QuietBrowser");
        try
        {
            if (!Directory.Exists(fresh) && Directory.Exists(old)) Directory.Move(old, fresh);
        }
        catch
        {
            // old copy still running or locked: keep using it so no settings are lost
            if (Directory.Exists(old) && !Directory.Exists(fresh)) return old;
        }
        return fresh;
    }

    /// <summary>Data folder of the running profile.</summary>
    public static string DataDir { get; } = RunFlags.IsGuest ? RunFlags.GuestDir
        : RunFlags.ProfileName.Length == 0 ? BaseDataDir : Path.Combine(BaseDataDir, "Users", RunFlags.ProfileName);

    private static string FilePath => Path.Combine(DataDir, "settings.json");

    public string ThemePreset { get; set; } = "Search Light";
    public string PrimaryColor { get; set; } = "#FFFFFF";
    public string SecondaryColor { get; set; } = "#DFE8F5";
    public string AccentColor { get; set; } = "#171717";
    /// <summary>Colour of the browser's own written text (Settings > Themes). Empty = automatic (dark or light text to fit the window colour).</summary>
    public string TextColor { get; set; } = "";
    public bool UseGradient { get; set; }
    /// <summary>One to four theme colours (the + button in the colour popover and Settings > Themes). Empty = classic Primary/Secondary.</summary>
    public List<string> GradientStops { get; set; } = new();
    public double GradientAngle { get; set; } = 45;
    public bool TintWindowWithSpace { get; set; } = true;
    public bool UseLetterFavicons { get; set; } = false;
    /// <summary>Selected procedural texture (None disables it), over the window background, sidebar, and new-tab page.</summary>
    public string BackgroundTexture { get; set; } = "None";
    /// <summary>1-100: how strong the texture is.</summary>
    public int TextureStrength { get; set; } = 50;
    /// <summary>Tabs lean toward the pointer with a soft bounce and a light shine (MainWindow.TabPhysics.cs).</summary>
    public bool TabPhysics { get; set; } = true;
    public bool GlassWindow { get; set; } = false;
    public bool AutoFloatVideo { get; set; } = false;

    // Membership card (Settings > Card): name is asked for on first start; number and date are created once.
    public string CardName { get; set; } = "";
    public string CardNumber { get; set; } = "";
    public DateTime CardSince { get; set; } = DateTime.MinValue;
    /// <summary>True once the "what is your name?" prompt was answered or skipped, so it never nags again.</summary>
    public bool CardNameAsked { get; set; } = false;
    /// <summary>True once the one-time "make default browser?" offer was shown.</summary>
    public bool DefaultBrowserAsked { get; set; } = false;

    public bool IsolateSpaceProfiles { get; set; }
    public bool GeneralAutofillEnabled { get; set; }
    /// <summary>Download folder; empty = WebView2's default (the user's Downloads folder).</summary>
    public string DownloadFolder { get; set; } = "";
    /// <summary>Show a Save As dialog for every download.</summary>
    public bool AskWhereToSave { get; set; } = false;

    public string NewTabMode { get; set; } = "Dia bar";
    public string DefaultHomeUrl { get; set; } = "https://www.ecosia.org";
    public bool AdsEnabled { get; set; } = true;
    public bool VerticalTabs { get; set; } = true;
    public bool SidebarVisible { get; set; } = true;
    public bool WideSidebar { get; set; } = true;
    public double SidebarWidth { get; set; } = 252;
    public string ActiveSpace { get; set; } = "Study";

    public HashSet<string> PausedAdSites { get; set; } = new();
    /// <summary>"origin|scheme" pairs that may open another app without asking.</summary>
    public List<string> AllowedProtocolSites { get; set; } = new();
    public HashSet<string> DarkSites { get; set; } = new();
    public List<ReadingListEntry> ReadingList { get; set; } = new();
    /// <summary>Saved sessions (0.14.89): named lists of tab addresses.</summary>
    public List<SessionEntry> Sessions { get; set; } = new();
    /// <summary>Folder for folder sync (0.14.91); empty = off.</summary>
    public string SyncFolder { get; set; } = "";
    /// <summary>Focus mode / website blocker (0.14.92): master switch, host list, optional hours "HH:mm-HH:mm".</summary>
    public bool FocusMode { get; set; } = false;
    /// <summary>Smooth scrolling (0.14.94), default on; off = --disable-smooth-scrolling (restart).</summary>
    public bool SmoothScrolling { get; set; } = true;
    public string BlockedSites { get; set; } = "";
    public string BlockedHours { get; set; } = "";
    /// <summary>Sync at start and on close (0.14.91).</summary>
    public bool SyncAuto { get; set; } = false;
    /// <summary>Block pop-ups opened without a click (0.14.50).</summary>
    public bool BlockPopups { get; set; } = true;
    public HashSet<string> PopupAllowedSites { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Block third-party cookies (0.14.51, engine switch, restart to apply, UNVERIFIED flag).</summary>
    public bool BlockThirdPartyCookies { get; set; } = false;
    /// <summary>Send Global Privacy Control + Do Not Track (0.14.52).</summary>
    public bool SendPrivacySignals { get; set; } = false;
    /// <summary>Block autoplay with sound (0.14.53, engine switch, restart to apply).</summary>
    public bool BlockAutoplaySound { get; set; } = false;
    /// <summary>Custom keyboard shortcuts: action id (e.g. "t", "S+n") -> new combo id ("S+q"), 0.14.55.</summary>
    public Dictionary<string, string> CustomShortcuts { get; set; } = new();
    /// <summary>Custom website shortcuts: combo id (e.g. "S+q") -> an HTTP(S) URL.</summary>
    public Dictionary<string, string> CustomUrlShortcuts { get; set; } = new();
    /// <summary>Default page font (empty = each site's own) and minimum font size in px (0 = off), 0.14.56.</summary>
    public string PageFont { get; set; } = "";
    public int MinFontSize { get; set; } = 0;
    /// <summary>Caret browsing (F7, engine switch, restart) and high-contrast pages (live), 0.14.71.</summary>
    public bool CaretBrowsing { get; set; } = false;
    public bool HighContrastPages { get; set; } = false;
    /// <summary>Preferred website languages, comma list (0.14.57). Empty = Windows language. Restart to apply.</summary>
    public string WebsiteLanguages { get; set; } = "";
    /// <summary>Proxy (0.14.58): "Use Windows settings" | "No proxy" | "Manual"; address like 127.0.0.1:8080; bypass list. Restart to apply.</summary>
    public string ProxyMode { get; set; } = "Use Windows settings";
    public string ProxyAddress { get; set; } = "";
    public string ProxyBypass { get; set; } = "";
    /// <summary>Clear on exit (0.14.62), all off by default.</summary>
    public bool ExitClearHistory { get; set; } = false;
    public bool ExitClearDownloads { get; set; } = false;
    public bool ExitClearCookies { get; set; } = false;
    public bool ExitClearCache { get; set; } = false;
    public HashSet<string> MobileSiteHosts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> KeepAwakeSites { get; set; } = new();
    public bool ShowBookmarksBar { get; set; }
    public List<BookmarkEntry> Bookmarks { get; set; } = new();
    /// <summary>Extension ids pinned to the icon dock next to the puzzle button.</summary>
    public HashSet<string> PinnedExtensions { get; set; } = new();
    public Dictionary<string, List<string>> HiddenSelectorsByHost { get; set; } = new();

    public List<PinnedSite> Pins { get; set; } = new()
    {
        new PinnedSite { Url = "https://www.ecosia.org", Title = "Ecosia" },
        new PinnedSite { Url = "https://github.com", Title = "GitHub" },
        new PinnedSite { Url = "https://www.youtube.com", Title = "YouTube" },
    };

    public List<SpaceInfo> Spaces { get; set; } = SpaceInfo.Defaults();

    public static BrowserSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<BrowserSettings>(File.ReadAllText(FilePath));
                if (s != null)
                {
                    if (!s.AggressiveSleepMigrated)
                    {
                        s.AutoSuspendMinutes = Math.Min(s.AutoSuspendMinutes <= 0 ? 10 : s.AutoSuspendMinutes, 2);
                        s.AggressiveSleepMigrated = true;
                    }
                    // One-time: move existing installs to the low-RAM defaults (values the user changed are kept)
                    if (!s.LowRamMigrated)
                    {
                        s.SpeedFirst = false;
                        if (s.AutoDiscardMinutes == 12) s.AutoDiscardMinutes = 5;
                        if (s.MaxLiveBackgroundTabs == 4) s.MaxLiveBackgroundTabs = 2;
                        s.LowRamMigrated = true;
                    }
                    if (s.Spaces.Count == 0) s.Spaces = SpaceInfo.Defaults();
                    // Never rewrite the user's chosen search engine, home URL, shortcuts or pins: fresh installs already default to Ecosia.
                    if (s.TrackingPreventionLevel is not ("Off" or "Basic" or "Balanced" or "Strict"))
                        s.TrackingPreventionLevel = s.PreventCrossSiteTracking ? "Balanced" : "Off";
                    else if (!s.PreventCrossSiteTracking && s.TrackingPreventionLevel == "Balanced")
                        s.TrackingPreventionLevel = "Off";
                    s.PreventCrossSiteTracking = s.TrackingPreventionLevel != "Off";
                    if (string.IsNullOrWhiteSpace(s.HomePageUrl)) s.HomePageUrl = s.DefaultHomeUrl ?? "";
                    s.DefaultHomeUrl = s.HomePageUrl;
                    // One-time visual migration for untouched v1 defaults so the Search-inspired theme applies
                    if (s.UiVersion < 2)
                    {
                        if (s.ThemePreset == "Midnight" && s.PrimaryColor == "#1A1B26" && s.SecondaryColor == "#16161E")
                        {
                            s.ThemePreset = "Search Light";
                            s.PrimaryColor = "#FFFFFF";
                            s.SecondaryColor = "#DFE8F5";
                            s.AccentColor = "#171717";
                            s.NewTabWallpaperColor = "#F5F5F4";
                            s.TintWindowWithSpace = true;
                            for (int i = 0; i < s.Spaces.Count; i++)
                            {
                                var sp = s.Spaces[i];
                                if (sp.ColorHex is "#7AA2F7" or "#9ECE6A" or "#E0AF68")
                                {
                                    sp.ColorHex = i switch
                                    {
                                        0 => "#DFE8F5",
                                        1 => "#F3E0E3",
                                        2 => "#DCEFDF",
                                        _ => "#E9E7E2"
                                    };
                                }
                            }
                        }
                        s.UiVersion = 2;
                    }
                    if (s.UiVersion < 3)
                    {
                        if (string.Equals(s.NewTabMode, "Home", StringComparison.OrdinalIgnoreCase)
                            && string.Equals(s.HomePageUrl, "https://www.ecosia.org", StringComparison.OrdinalIgnoreCase))
                            s.NewTabMode = "Dia bar";
                        s.UiVersion = 3;
                    }
                    // The Search presets now show the ground colour they really paint in the Primary box (white / #1C1C1C).
                    // Settings saved by older versions still hold the old Primary values; untouched ones are moved over (a hand-edited preset is "Custom", so it is never hit).
                    if (s.ThemePreset == "Search Light" && string.Equals(s.PrimaryColor, "#F5F5F4", StringComparison.OrdinalIgnoreCase)) s.PrimaryColor = "#FFFFFF";
                    if (s.ThemePreset == "Search Dark" && string.Equals(s.PrimaryColor, "#1D1D1D", StringComparison.OrdinalIgnoreCase)) s.PrimaryColor = "#1C1C1C";
                    return s;
                }
            }
        }
        catch
        {
            // Primary settings.json unreadable/corrupt: recover the most recent automatic backup instead of wiping settings.
            try
            {
                string bak = FilePath + ".backup.json";
                if (File.Exists(bak))
                {
                    var s = JsonSerializer.Deserialize<BrowserSettings>(File.ReadAllText(bak));
                    if (s != null && s.Spaces.Count > 0) return s;
                }
            }
            catch { }
        }
        return new BrowserSettings { AggressiveSleepMigrated = true, LowRamMigrated = true };
    }

    private static DateTime _lastBackupWrite = DateTime.MinValue;

    public void Save()
    {
        Directory.CreateDirectory(DataDir);
        if (AutoBackupSettings && File.Exists(FilePath) && (DateTime.UtcNow - _lastBackupWrite).TotalSeconds >= 45)
        {
            try
            {
                string prev = FilePath + ".prev.json";
                string bak = FilePath + ".backup.json";
                if (File.Exists(bak)) File.Copy(bak, prev, true);
                File.Copy(FilePath, bak, true);
                _lastBackupWrite = DateTime.UtcNow;
            }
            catch { }
        }
        string json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        string tmp = FilePath + "." + Environment.ProcessId + ".tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, FilePath, true);
    }
}

public static class AdBlocker
{
    public static readonly string[] DefaultRules =
    {
        "doubleclick.net", "googlesyndication.com", "googleadservices.com", "adservice.google.com",
        "google-analytics.com", "adnxs.com", "taboola.com", "outbrain.com", "scorecardresearch.com",
        "criteo.com", "criteo.net", "pubmatic.com", "rubiconproject.com", "openx.net",
        "amazon-adsystem.com", "moatads.com", "advertising.com", "adsrvr.org", "quantserve.com",
        "hotjar.com", "casalemedia.com", "smartadserver.com", "adform.net", "yieldmo.com",
        "2mdn.net", "serving-sys.com", "zedo.com", "mathtag.com",
    };

    private static HashSet<string> _rules = new(DefaultRules, StringComparer.OrdinalIgnoreCase);

    public const string CosmeticCss = """
ins.adsbygoogle,.adsbygoogle,[id^="google_ads"],[id^="div-gpt-ad"],.ad-banner,.ad-container,.ad-slot,.advert,.advertisement,[aria-label="Advertisement"],
#masthead-ad,ytd-ad-slot-renderer,ytd-display-ad-renderer,ytd-promoted-sparkles-web-renderer,ytd-banner-promo-renderer,.ytp-ad-overlay-container{display:none!important}

""";

    /// <summary>Loads DefaultRules plus optional blocklist.txt (one domain per line, or hosts-file format).</summary>
    public static void Load()
    {
        var rules = new HashSet<string>(DefaultRules, StringComparer.OrdinalIgnoreCase);
        try
        {
            string file = Path.Combine(BrowserSettings.DataDir, "blocklist.txt");
            if (File.Exists(file))
            {
                foreach (string raw in File.ReadLines(file))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith('#')) continue;
                    string[] parts = line.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    string domain = parts.Length > 1 ? parts[1] : parts[0];
                    if (domain.Contains('.')) rules.Add(domain.ToLowerInvariant());
                }
            }
        }
        catch
        {
            // ignore unreadable blocklist
        }
        _rules = rules;
    }

    public static bool IsBlocked(string host)
    {
        host = host.ToLowerInvariant();
        while (true)
        {
            if (_rules.Contains(host)) return true;
            int i = host.IndexOf('.');
            if (i < 0) return false;
            host = host.Substring(i + 1);
        }
    }
}

public class BrowserTab : INotifyPropertyChanged
{
    private string _title = "New tab";
    private string _url;
    private ImageSource? _icon;
    private bool _playing;
    private bool _muted;
    private bool _suspended;
    private bool _loading;
    private bool _canGoBack;
    private bool _canGoForward;
    private TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public BrowserTab(string? url, string spaceName, bool isPrivate = false)
    {
        _url = url ?? "";
        SpaceName = spaceName;
        IsPrivate = isPrivate;
        string host = UrlUtil.HostOf(url);
        if (host.Length > 0) _title = host;
        View = new WebView2 { Visibility = Visibility.Collapsed };
    }

    public WebView2 View { get; private set; }
    public bool IsPrivate { get; }
    public long FaviconGeneration { get; set; }

    /// <summary>True when the page was unloaded (WebView2 disposed) to free memory; it reloads from Url when opened.</summary>
    public bool Discarded { get; set; }
    /// <summary>The tab has been closed; a page engine still starting for it must be thrown away.</summary>
    public bool Closed { get; set; }

    /// <summary>Gives the tab a brand-new, empty WebView2 (used after the old one is disposed to free RAM).</summary>
    public void ReplaceView()
    {
        View = new WebView2 { Visibility = Visibility.Collapsed };
        _ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Initializing = false;
        CanGoBack = false;
        CanGoForward = false;
        IsLoading = false;
    }
    public string SpaceName { get; }
    public bool Initializing { get; set; }
    /// <summary>The page's renderer crashed while the tab was in the background: reload when opened (MainWindow.Crash.cs).</summary>
    public bool CrashedPending { get; set; }
    /// <summary>Host whose certificate failed while this tab was on it, and the error (MainWindow.SiteInfo.cs).</summary>
    public string? CertErrorHost { get; set; }
    public string? CertErrorStatus { get; set; }
    public int BlockedCount { get; set; }
    public DateTime? InactiveSince { get; set; }

    /// <summary>Per-tab volume limit 0..1 (MainWindow.TabVolume.cs).</summary>
    public double Volume { get; set; } = 1;

    public bool Suspended
    {
        get => _suspended;
        set
        {
            if (_suspended == value) return;
            _suspended = value;
            Raise(nameof(Suspended));
            Raise(nameof(TabOpacity));
        }
    }

    public double TabOpacity => _suspended ? 0.38 : 1.0;

    public bool IsLoading
    {
        get => _loading;
        set { if (_loading == value) return; _loading = value; Raise(nameof(IsLoading)); }
    }

    public bool CanGoBack
    {
        get => _canGoBack;
        set { if (_canGoBack == value) return; _canGoBack = value; Raise(nameof(CanGoBack)); }
    }

    public bool CanGoForward
    {
        get => _canGoForward;
        set { if (_canGoForward == value) return; _canGoForward = value; Raise(nameof(CanGoForward)); }
    }

    /// <summary>Completes once the WebView2 core has been created (or creation has failed).</summary>
    public Task Ready => _ready.Task;
    public void MarkReady() => _ready.TrySetResult();

    public string Title
    {
        get => _title;
        set { if (_title == value) return; _title = value; Raise(nameof(Title)); Raise(nameof(HoverText)); }
    }

    public string Url
    {
        get => _url;
        set { if (_url == value) return; _url = value; Raise(nameof(Url)); Raise(nameof(Letter)); Raise(nameof(HoverText)); }
    }

    /// <summary>Tab hover preview (0.14.42): title on the first line, address on the second.</summary>
    public string HoverText
    {
        get
        {
            string url = string.IsNullOrEmpty(_url) || _url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) ? "" : _url;
            string title = string.IsNullOrWhiteSpace(_title) ? (url.Length > 0 ? url : "New tab") : _title;
            if (url.Length > 120) url = url.Substring(0, 117) + "…";
            return url.Length == 0 || url == title ? title : title + "\n" + url;
        }
    }

    public string Letter => UrlUtil.LetterFor(_url);

    // Tab groups (0.14.33): a named, coloured group inside a Space. Collapsed groups show only their first tab.
    private string _groupName = "", _groupColor = "", _groupLabel = "";
    private bool _groupCollapsed, _groupHidden;
    public string GroupName { get => _groupName; set { if (_groupName == value) return; _groupName = value; Raise(nameof(GroupName)); Raise(nameof(HasGroup)); } }
    public string GroupColor { get => _groupColor; set { if (_groupColor == value) return; _groupColor = value; Raise(nameof(GroupColor)); Raise(nameof(GroupBrush)); } }
    public bool GroupCollapsed { get => _groupCollapsed; set { if (_groupCollapsed == value) return; _groupCollapsed = value; Raise(nameof(GroupCollapsed)); } }
    public bool GroupHidden { get => _groupHidden; set { if (_groupHidden == value) return; _groupHidden = value; Raise(nameof(GroupHidden)); } }
    public string GroupLabel { get => _groupLabel; set { if (_groupLabel == value) return; _groupLabel = value; Raise(nameof(GroupLabel)); Raise(nameof(HasGroupLabel)); } }
    public bool HasGroup => _groupName.Length > 0;
    public bool HasGroupLabel => _groupLabel.Length > 0;
    public Brush GroupBrush
    {
        get
        {
            try { if (_groupColor.Length > 0) return new SolidColorBrush((Color)ColorConverter.ConvertFromString(_groupColor)); } catch { }
            return Brushes.Transparent;
        }
    }

    public ImageSource? Icon
    {
        get => _icon;
        set { _icon = value; Raise(nameof(Icon)); }
    }

    public bool IsPlayingAudio
    {
        get => _playing;
        set { if (_playing == value) return; _playing = value; Raise(nameof(IsPlayingAudio)); }
    }

    private bool _inSplit;
    private string _splitHint = "";

    /// <summary>True for the tab that is shown in the split view right now (MainWindow.Split.cs, MarkSplitTab). The tab bar shows a split mark on it.</summary>
    public bool IsInSplit
    {
        get => _inSplit;
        set { if (_inSplit == value) return; _inSplit = value; Raise(nameof(IsInSplit)); }
    }

    /// <summary>Tooltip for the split mark: which other pages are open next to this tab.</summary>
    public string SplitHint
    {
        get => _splitHint;
        set { if (_splitHint == value) return; _splitHint = value; Raise(nameof(SplitHint)); }
    }

    public bool IsMuted
    {
        get => _muted;
        set { if (_muted == value) return; _muted = value; Raise(nameof(IsMuted)); }
    }

    /// <summary>Suspends the hidden page if it has been idle long enough. Returns true if the tab is now suspended.</summary>
    public async Task<bool> SuspendIfIdleAsync(TimeSpan idleFor, bool keepAwake)
    {
        if (keepAwake || IsPlayingAudio || Suspended || InactiveSince is null) return false;
        if (DateTime.UtcNow - InactiveSince.Value < idleFor) return false;
        var core = View.CoreWebView2;
        if (core is null || View.Visibility == Visibility.Visible) return false;
        try
        {
            Suspended = await core.TrySuspendAsync();
        }
        catch
        {
            Suspended = false;
        }
        return Suspended;
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// A pin folder. With a FeedUrl it is an "Infinite Folder" (what 0.14.x first called a Live Folder): it follows an
/// RSS/Atom feed and keeps collecting entries (MainWindow.InfiniteFolder.cs). The names IsLiveFolder / FeedItems are
/// kept so older settings.json files still load.
/// </summary>
public class PinFolder
{
    public string Name { get; set; } = "Folder";
    public string FeedUrl { get; set; } = "";
    public bool IsLiveFolder { get; set; }
    public bool Expanded { get; set; } = true;
    /// <summary>Old titles-only list from the first Live Folder version. Not written to anymore.</summary>
    public List<string> FeedItems { get; set; } = new();
    public List<FeedEntry> Entries { get; set; } = new();
    public DateTime? LastRefreshed { get; set; }
    public string LastError { get; set; } = "";

    [JsonIgnore]
    public int UnreadCount => Entries.Count(e => !e.Seen && !e.Hidden);
    [JsonIgnore]
    public int VisibleCount => Entries.Count(e => !e.Hidden);
}

/// <summary>One article in an Infinite Folder.</summary>
public class FeedEntry
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime Published { get; set; } = DateTime.Now;
    public bool Seen { get; set; }
    /// <summary>Removed by the user. Kept (not deleted) so the next refresh does not bring it back.</summary>
    public bool Hidden { get; set; }
}

public class ReadingListEntry
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public bool Read { get; set; }
}

public class SessionEntry
{
    public string Name { get; set; } = "";
    public DateTime SavedAt { get; set; } = DateTime.Now;
    public List<string> Urls { get; set; } = new();
}

public class SearchEngineEntry
{
    public string Name { get; set; } = "";
    public string Keyword { get; set; } = "";
    public string Url { get; set; } = "";
}

public class ClosedWindowEntry
{
    public List<string> Urls { get; set; } = new();
    public DateTime ClosedAt { get; set; } = DateTime.Now;
}

public class BookmarkEntry
{
    /// <summary>"" = directly on the bookmarks bar.</summary>
    public string Folder { get; set; } = "";
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime AddedAt { get; set; } = DateTime.Now;
}

public class HistoryEntry
{
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime VisitedAt { get; set; } = DateTime.Now;
}

public class DownloadEntry
{
    public string FileName { get; set; } = "";
    public string Url { get; set; } = "";
    public DateTime StartedAt { get; set; } = DateTime.Now;
    public string Status { get; set; } = "Started";
    /// <summary>Full path of the file (0.14.10+; older entries only have FileName in the Downloads folder).</summary>
    public string FilePath { get; set; } = "";
    public long TotalBytes { get; set; }
    public long ReceivedBytes { get; set; }
}

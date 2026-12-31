using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

// Engine setup (low-RAM Chromium switches, extensions on), Chrome Web Store / Edge Add-ons installs,
// per-profile extension registration, the Extensions manager window (Ctrl+Shift+E or ">extensions"),
// and HTML fullscreen (video players) that hides the browser chrome.
// Everything UI here is built in code on purpose: no MainWindow.xaml edits needed (see PROJECT_CONTEXT.md).
public partial class MainWindow
{
    private readonly Dictionary<string, Task> _extSync = new();
    private readonly Dictionary<string, string> _extErrors = new();
    private readonly HashSet<string> _extInstalling = new();
    private string? _lastOfferedExtId;
    private bool _engineFallback;
    private Window? _extWindow;
    private StackPanel? _extListPanel;
    private TextBlock? _extStatusText;

    // ---------------------------------------------------------------- engine

    /// <summary>Profile folder name for a Space: one shared "Default" profile unless per-Space isolation is on.</summary>
    private string EnvKeyFor(string spaceName)
    {
        string key = _isolationActive ? new string(spaceName.Where(char.IsLetterOrDigit).ToArray()) : "Default";
        return key.Length == 0 ? "Space" : key;
    }

    /// <summary>Chromium switches. Kept conservative: nothing here disables DRM, passkeys, site isolation or Safe Browsing.</summary>
    private string BuildBrowserArguments()
    {
        var args = new List<string>();
        // Speed: a page in front must never be treated as hidden or put in Windows efficiency mode (see MainWindow.Speed.cs).
        var disabled = new List<string> { "CalculateNativeWinOcclusion", "UseEcoQoSForBackgroundProcess" };
        args.Add("--disable-renderer-backgrounding");
        args.Add("--enable-gpu-rasterization");
        if (_settings.SpeedFirst)
        {
            // 0.14.48 UNVERIFIED: override the GPU blocklist only in the explicit speed-over-memory mode.
            args.Add("--ignore-gpu-blocklist");
        }
        else if (_settings.LowMemoryMode)
        {
            args.Add("--process-per-site");                       // one renderer per site, shared by all its tabs
            if (_settings.RendererProcessLimit > 0)
                args.Add("--renderer-process-limit=" + _settings.RendererProcessLimit);
            disabled.Add("BackForwardCache");                     // back/forward cache keeps whole pages alive in RAM
        }
        if (_settings.ExtremeLowMemory) args.Add("--enable-low-end-device-mode");
        if (!_settings.SmoothScrolling) args.Add("--disable-smooth-scrolling");   // 0.14.94 (MainWindow.SmoothScroll.cs), UNVERIFIED
        // Spell check: use the Windows spell checker (red underlines; suggestions show in the normal right-click menu).
        // Nothing is sent to an online spelling service.
        // One --enable-features switch only: Chromium keeps just the last one when a switch is repeated.
        var enabled = new List<string>();
        if (_settings.SpellCheck) enabled.Add("WinUseBrowserSpellChecker");
        else args.Add("--disable-spell-checking");
        // 0.14.51 UNVERIFIED: Chromium switch that blocks third-party cookies (WebView2 SDK 1.0.2957.106 has no API for it).
        if (_settings.BlockThirdPartyCookies) args.Add("--test-third-party-cookie-phaseout");
        if (_settings.BlockAutoplaySound) args.Add("--autoplay-policy=document-user-activation-required");   // 0.14.53, UNVERIFIED
        var langs = PreferredLanguages();   // MainWindow.Languages.cs (UNVERIFIED switch)
        if (langs.Count > 0) args.Add("--accept-lang=" + string.Join(",", langs));
        args.AddRange(ProxySwitches());   // MainWindow.Proxy.cs
        if (_settings.CaretBrowsing) args.Add("--enable-caret-browsing");   // 0.14.71 (MainWindow.Caret.cs), UNVERIFIED
        if (SecureDnsFeature() is string doh) enabled.Add(doh);        // MainWindow.SecureDns.cs (UNVERIFIED)
        if (enabled.Count > 0) args.Add("--enable-features=" + string.Join(",", enabled));
        if (disabled.Count > 0) args.Add("--disable-features=" + string.Join(",", disabled));
        if (!string.IsNullOrWhiteSpace(_settings.ExtraBrowserArguments)) args.Add(_settings.ExtraBrowserArguments.Trim());
        return string.Join(" ", args);
    }

    private async Task<CoreWebView2Environment> CreateEnvironmentAsync(string folder)
    {
        if (RunFlags.Bench)
            return await CoreWebView2Environment.CreateAsync(null, folder,
                new CoreWebView2EnvironmentOptions { IsCustomCrashReportingEnabled = true });   // plain engine, see RunFlags
        var opts = new CoreWebView2EnvironmentOptions(customSchemeRegistrations: LemnisSchemes())
        {
            AdditionalBrowserArguments = BuildBrowserArguments(),
            AreBrowserExtensionsEnabled = _settings.ExtensionsEnabled,
            IsCustomCrashReportingEnabled = true,
        };
        var wantLangs = PreferredLanguages();
        if (wantLangs.Count > 0) opts.Language = wantLangs[0];
        WriteSpellLanguagesToProfile(folder);   // MainWindow.SpellLanguages.cs
        try
        {
            return await CoreWebView2Environment.CreateAsync(null, folder, opts);
        }
        catch (Exception)
        {
            // Old runtime or a rejected switch: start the plain engine so the browser still works.
            _engineFallback = true;
            try
            {
                return await CoreWebView2Environment.CreateAsync(null, folder,
                    new CoreWebView2EnvironmentOptions(customSchemeRegistrations: LemnisSchemes())
                    {
                        IsCustomCrashReportingEnabled = true,
                    });
            }
            catch (Exception) { }
            return await CoreWebView2Environment.CreateAsync(null, folder,
                new CoreWebView2EnvironmentOptions { IsCustomCrashReportingEnabled = true });
        }
    }

    private CoreWebView2TrackingPreventionLevel TrackingLevelEnum() => _settings.TrackingPreventionLevel switch
    {
        "Off" => CoreWebView2TrackingPreventionLevel.None,
        "Basic" => CoreWebView2TrackingPreventionLevel.Basic,
        "Strict" => CoreWebView2TrackingPreventionLevel.Strict,
        _ => CoreWebView2TrackingPreventionLevel.Balanced,
    };

    private void ApplyTrackingPreventionToAllCores()
    {
        foreach (var w in AllWindows.ToList())
            foreach (var t in w.AllTabsForEngine())
                if (t.View?.CoreWebView2 is { } core)
                    try { core.Profile.PreferredTrackingPreventionLevel = TrackingLevelEnum(); } catch { }
        PreventCrossSiteTrackingCheck.IsChecked = _settings.PreventCrossSiteTracking;
        RefreshSettingsControlValues();
    }

    private void ApplyEngineSettings(CoreWebView2 core)
    {
        try
        {
            core.Settings.IsGeneralAutofillEnabled = _settings.GeneralAutofillEnabled;
            ApplyPhishingProtection(core);   // MainWindow.Phishing.cs
            // Chromium's native autosave stays off: logins are handled by the chosen keeper extension or Lemnis's local DPAPI vault.
            core.Settings.IsPasswordAutosaveEnabled = false;
        }
        catch
        {
            // older runtime
        }
        try
        {
            core.Profile.PreferredTrackingPreventionLevel = TrackingLevelEnum();
        }
        catch
        {
            // older runtime
        }
        core.ContainsFullScreenElementChanged += (s, e) =>
        {
            if (_active?.View.CoreWebView2 == core) SetPageFullscreen(core.ContainsFullScreenElement);
        };
    }

    // ---------------------------------------------------------------- extension registration

    private IEnumerable<BrowserTab> AllTabsForEngine() =>
        _spaces.SelectMany(s => s.Tabs).Concat(AllPinnedSites().Where(p => p.LiveTab != null).Select(p => p.LiveTab!)).Distinct();

    /// <summary>Called from WireTabAsync before the first navigation, so content scripts see the first page.</summary>
    private async Task RegisterExtensionsAsync(BrowserTab tab, CoreWebView2 core)
    {
        if (RunFlags.Bench || !_settings.ExtensionsEnabled || tab.IsPrivate) return;   // InPrivate profiles get no extensions
        string key = EnvKeyFor(tab.SpaceName);
        if (!_extSync.TryGetValue(key, out var task) || task.IsFaulted)
        {
            task = SyncProfileExtensionsAsync(key, core.Profile);
            _extSync[key] = task;
        }
        // Never let extension registration hold the first page hostage: wait at most 5 s, then carry on
        // (registration keeps running; only content scripts on that very first page could be missed).
        try { await Task.WhenAny(task, Task.Delay(5000)); } catch { }
        if (!task.IsCompleted)
        {
            StartupLog.Mark("extension registration still running after 5 s, continuing without it");
            _ = task.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);   // observe late failures
        }
        else if (task.IsFaulted) { _ = task.Exception; }
    }

    /// <summary>
    /// Makes the WebView2 profile match extensions.json. WebView2 remembers added extensions inside the profile,
    /// so a marker file (Profiles\{key}\qb-extensions.json: runtimeId -> folder) tracks which folder each was added from.
    /// </summary>
    private async Task SyncProfileExtensionsAsync(string key, CoreWebView2Profile profile)
    {
        var wanted = ExtensionStore.Load();
        string markerPath = Path.Combine(BrowserSettings.DataDir, "Profiles", key, "qb-extensions.json");
        var marker = LoadMarker(markerPath);

        IReadOnlyList<CoreWebView2BrowserExtension> installed;
        try
        {
            installed = await profile.GetBrowserExtensionsAsync();
            _extErrors.Remove("*");
        }
        catch (Exception ex)
        {
            _extErrors["*"] = "This WebView2 runtime cannot run extensions (update the Evergreen runtime): " + ex.Message;
            return;
        }

        var live = new Dictionary<string, CoreWebView2BrowserExtension>();
        foreach (var installedExt in installed)
        {
            var rec = wanted.FirstOrDefault(r => r.EffectiveId == installedExt.Id);
            bool current = rec != null
                && marker.TryGetValue(installedExt.Id, out var addedFrom)
                && string.Equals(addedFrom, rec.Folder, StringComparison.OrdinalIgnoreCase);
            if (current)
            {
                live[installedExt.Id] = installedExt;
                continue;
            }
            try { await installedExt.RemoveAsync(); } catch { }
            marker.Remove(installedExt.Id);
        }

        foreach (var rec in wanted)
        {
            if (!Directory.Exists(rec.Folder))
            {
                _extErrors[rec.Id] = "Files are missing; remove it and add it again.";
                continue;
            }
            if (!live.TryGetValue(rec.EffectiveId, out var ext))
            {
                try
                {
                    ext = await profile.AddBrowserExtensionAsync(rec.Folder);
                    marker[ext.Id] = rec.Folder;
                    live[ext.Id] = ext;
                    if (ext.Id != rec.EffectiveId) ExtensionStore.SetRuntimeId(rec.Id, ext.Id);
                    _extErrors.Remove(rec.Id);
                }
                catch (Exception addError)
                {
                    _extErrors[rec.Id] = addError.Message;
                    continue;
                }
            }
            try
            {
                if (ext.IsEnabled != rec.Enabled) await ext.EnableAsync(rec.Enabled);
            }
            catch
            {
                // ignore
            }
        }
        SaveMarker(markerPath, marker);
    }

    private static Dictionary<string, string> LoadMarker(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new();
        }
        catch
        {
            // rebuild
        }
        return new();
    }

    private static void SaveMarker(string path, Dictionary<string, string> marker)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(marker));
        }
        catch
        {
            // best effort
        }
    }

    /// <summary>After install/remove/toggle: resync every profile that has a live page; others sync when their next tab starts.</summary>
    private async Task ResyncAllProfilesAsync()
    {
        try { await ResyncCoreAsync(); } finally { RefreshUboState(); }
    }

    private async Task ResyncCoreAsync()
    {
        foreach (string key in _envCache.Keys.ToList())
        {
            _extSync.Remove(key);
            var core = AllTabsForEngine()
                .FirstOrDefault(t => !t.IsPrivate && t.View.CoreWebView2 != null && EnvKeyFor(t.SpaceName) == key)
                ?.View.CoreWebView2;
            if (core == null) continue;
            var task = SyncProfileExtensionsAsync(key, core.Profile);
            _extSync[key] = task;
            try { await task; } catch { }
        }
        _extIcons.Clear();
        RefreshExtensionDock();
    }

    // ---------------------------------------------------------------- built-in uBlock Origin Lite

    /// <summary>True while uBlock Origin Lite is installed, enabled and accepted by WebView2. The internal domain list then stands down (no double blocking, less RAM).</summary>
    private volatile bool _uboActive;

    private void RefreshUboState()
    {
        _uboActive = _settings.ExtensionsEnabled && _settings.BakedUBlock &&
            ExtensionStore.Load().Any(r => r.Id == ExtensionStore.UBlockLiteId && r.Enabled) &&
            !_extErrors.ContainsKey(ExtensionStore.UBlockLiteId) && !_extErrors.ContainsKey("*");
        // uBlock Lite is the primary blocker while active. If it was removed, disabled or refused by WebView2,
        // switch the built-in blocker on for tabs that are already open (not only new ones).
        ApplyAdFilterToAllTabs();
    }

    /// <summary>Installs uBlock Origin Lite on first run (and again if its folder vanished), unless the owner removed it.</summary>
    private async Task EnsureBakedUBlockAsync()
    {
        if (!_settings.BakedUBlock || _settings.BakedUBlockRemoved) return;
        var have = ExtensionStore.Load().FirstOrDefault(r => r.Id == ExtensionStore.UBlockLiteId);
        if (have != null && Directory.Exists(have.Folder)) return;
        try
        {
            var rec = await ExtensionStore.InstallFromStoreAsync(ExtensionStore.UBlockLiteId, "chrome");
            await ResyncAllProfilesAsync();
            ShowToast(_extErrors.TryGetValue(rec.Id, out var err)
                ? "uBlock Origin Lite was saved but WebView2 refused it: " + Trunc(err, 90)
                : "uBlock Origin Lite is on · reload open tabs", OpenExtensionsWindow, "Manage", 8);
        }
        catch (Exception ex)
        {
            // offline or store unreachable: the small internal list keeps working, and the next start retries
            SetExtStatus("uBlock Origin Lite not installed yet: " + ex.Message);
        }
    }

    /// <summary>Startup: delete stale extension folders, then update store extensions every 3 days.</summary>
    private async void StartExtensionMaintenance()
    {
        try
        {
            if (!_settings.ExtensionsEnabled || RunFlags.Bench) return;
            await Task.Delay(8000);   // let the first page load before the store download / update checks start
            await Task.Run(() => ExtensionStore.PruneOrphans());
            RefreshUboState();
            await EnsureBakedUBlockAsync();
            await InstallPendingPasswordManagerAsync();
            if (DateTime.Now - _settings.LastExtensionUpdateCheck < TimeSpan.FromDays(3)) return;
            _settings.LastExtensionUpdateCheck = DateTime.Now;
            QueueSave();
            await UpdateExtensionsAsync(quiet: true);
        }
        catch
        {
            // best effort
        }
    }

    private async Task UpdateExtensionsAsync(bool quiet)
    {
        int updated = 0, failed = 0;
        foreach (var rec in ExtensionStore.Load().Where(r => r.Source is "chrome" or "edge"))
        {
            try
            {
                if (await ExtensionStore.UpdateIfNewerAsync(rec) != null) updated++;
            }
            catch
            {
                failed++;
            }
        }
        if (updated > 0) await ResyncAllProfilesAsync();
        RefreshExtensionsWindow();
        string msg = updated > 0 ? $"Updated {updated} extension(s) · reload tabs to use the new version"
                   : failed > 0 ? "Could not check some extensions for updates"
                   : "All extensions are up to date";
        SetExtStatus(msg);
        if (!quiet || updated > 0) ShowToast(msg);
    }

    // ---------------------------------------------------------------- store install

    /// <summary>When a store detail page is open, turns the store's own "Add to Chrome" / "Get" button into a working "Add to Lemnis" button and offers the toast.</summary>
    private void MaybeOfferStoreInstall(BrowserTab tab)
    {
        if (!_settings.ExtensionsEnabled) return;
        var r = ExtensionStore.StoreRefFromUrl(tab.Url);
        if (r == null) return;
        var (id, store) = r.Value;
        bool installed = ExtensionStore.Load().Any(x => x.Id == id);
        InjectStoreButtonHook(tab, id, store, installed);
        if (id == _lastOfferedExtId) return;
        _lastOfferedExtId = id;
        if (installed)
            ShowToast("This extension is already in Lemnis", OpenExtensionsWindow, "Manage", 6);
        else
            ShowToast("Add this extension to Lemnis?", () => _ = InstallFromStorePageAsync(id, store), "Add", 15);
    }

    private static void InjectStoreButtonHook(BrowserTab tab, string id, string store, bool installed)
    {
        var core = tab.View?.CoreWebView2;
        if (core == null) return;
        string idJson = JsonSerializer.Serialize(id);
        string storeJson = JsonSerializer.Serialize(store);
        string wantLabel = installed ? "Added to Lemnis" : "Add to Lemnis";
        string labelJson = JsonSerializer.Serialize(wantLabel);
        string js = $$"""
(function () {
  const extId = {{idJson}};
  const extStore = {{storeJson}};
  const targetLabel = {{labelJson}};
  const isInstalled = {{(installed ? "true" : "false")}};
  const matcher = /^(add to chrome|get|add to edge|install|remove from chrome|added to lemnis|add to lemnis)$/i;

  function patchText(btn, label) {
    const walker = document.createTreeWalker(btn, NodeFilter.SHOW_TEXT);
    let node, patched = false;
    while ((node = walker.nextNode())) {
      const t = (node.textContent || '').trim();
      if (matcher.test(t)) {
        if (node.textContent.trim() !== label) node.textContent = label;
        patched = true;
      }
    }
    if (!patched && matcher.test((btn.textContent || '').trim())) {
      btn.textContent = label;
    }
    btn.setAttribute('aria-label', label);
  }

  function hookButtons() {
    const buttons = document.querySelectorAll('button, [role="button"]');
    for (const btn of buttons) {
      const txt = (btn.innerText || btn.textContent || '').replace(/\s+/g, ' ').trim();
      const aria = (btn.getAttribute('aria-label') || '').trim();
      const isStoreBtn = matcher.test(txt) || /^(add to chrome|add to edge|get)$/i.test(aria);
      if (!isStoreBtn) continue;
      if (btn.dataset.qbExtId === extId && btn.dataset.qbExtLabel === targetLabel) continue;
      btn.dataset.qbExtId = extId;
      btn.dataset.qbExtLabel = targetLabel;
      patchText(btn, targetLabel);
      if (btn.dataset.qbExtWired !== '1') {
        btn.dataset.qbExtWired = '1';
        btn.addEventListener('click', function (e) {
          e.preventDefault();
          e.stopPropagation();
          e.stopImmediatePropagation();
          try {
            window.chrome.webview.postMessage(JSON.stringify({
              type: 'ext.install',
              id: btn.dataset.qbExtId,
              store: extStore
            }));
          } catch (err) {}
        }, true);
      }
    }
  }

  window.__qbExtHook && window.__qbExtHook.disconnect && window.__qbExtHook.disconnect();
  hookButtons();
  const obs = new MutationObserver(() => hookButtons());
  if (document.documentElement) obs.observe(document.documentElement, { childList: true, subtree: true });
  window.__qbExtHook = obs;
})();
""";
        try { _ = core.ExecuteScriptAsync(js); } catch { }
    }

    private async Task InstallFromStorePageAsync(string id, string store = "chrome")
    {
        if (!_settings.ExtensionsEnabled)
        {
            ShowToast("Extensions are off (ExtensionsEnabled in settings.json)");
            return;
        }
        if (!_extInstalling.Add(id)) return;
        ShowToast("Adding extension…", null, "Undo", 60);
        SetExtStatus("Downloading " + id + "…");
        try
        {
            var rec = await ExtensionStore.InstallFromStoreAsync(id, store);
            await ResyncAllProfilesAsync();
            string msg = _extErrors.TryGetValue(rec.Id, out var err)
                ? $"{rec.Name} was saved but WebView2 refused it: {Trunc(err, 120)}"
                : $"Added {rec.Name} · reload open tabs to use it";
            ShowToast(msg, OpenExtensionsWindow, "Manage", 8);
            SetExtStatus(msg);
        }
        catch (Exception ex)
        {
            ShowToast("Could not add extension: " + Trunc(ex.Message, 90), null, "Undo", 8);
            SetExtStatus("Failed: " + ex.Message);
        }
        finally
        {
            _extInstalling.Remove(id);
            RefreshExtensionsWindow();
            if (_active != null) MaybeOfferStoreInstall(_active);
        }
    }

    private async Task RunExtensionJobAsync(string message, Func<Task<ExtensionRecord>> job)
    {
        SetExtStatus(message);
        try
        {
            var rec = await job();
            await ResyncAllProfilesAsync();
            string msg = _extErrors.TryGetValue(rec.Id, out var err)
                ? $"{rec.Name} was saved but WebView2 refused it: {err}"
                : $"Added {rec.Name} {rec.Version} · reload open tabs to use it";
            SetExtStatus(msg);
            ShowToast(Trunc(msg, 100));
        }
        catch (Exception ex)
        {
            SetExtStatus("Failed: " + ex.Message);
        }
        RefreshExtensionsWindow();
    }

    private static string Trunc(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 1) + "…";

    private static string ExtUrl(ExtensionRecord rec, string page) =>
        $"chrome-extension://{rec.EffectiveId}/{page.TrimStart('/')}";

    // ---------------------------------------------------------------- dialogs (shared with Diagnostics)

    // Same greys as the main window (Search palette); used by the Extensions and Diagnostics windows.
    private (Brush Bg, Brush Fg, Brush Card, Brush Subtle) DialogColors()
    {
        var res = Application.Current.Resources;
        return ((Brush)res["SurfaceBrush"], (Brush)res["TextBrush"], (Brush)res["ControlBrush"], (Brush)res["SubtleBrush"]);
    }

    private static Button MakeDialogButton(string text)
    {
        var b = new Button { Content = text, Padding = new Thickness(12, 5, 12, 5), MinHeight = 28, Cursor = Cursors.Hand };
        if (Application.Current.MainWindow?.TryFindResource("ToolButton") is Style style) b.Style = style;
        return b;
    }

    private void SetExtStatus(string text)
    {
        if (_extStatusText != null) _extStatusText.Text = text;
    }

    // ---------------------------------------------------------------- Extensions window

    private void OpenExtensionsWindow()
    {
        if (_extWindow != null)
        {
            _extWindow.Activate();
            RefreshExtensionsWindow();
            return;
        }
        var (bg, fg, _, subtle) = DialogColors();
        var win = new Window
        {
            Title = "Extensions · Lemnis",
            Width = 600,
            Height = 660,
            MinWidth = 420,
            MinHeight = 360,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Foreground = fg,
            Icon = Icon,
            FontFamily = FontFamily,
        };

        var root = new DockPanel { Margin = new Thickness(18, 14, 18, 14), LastChildFill = true };

        var top = new StackPanel();
        DockPanel.SetDock(top, Dock.Top);
        top.Children.Add(new TextBlock { Text = "Extensions", FontSize = 22, FontWeight = FontWeights.SemiBold });
        top.Children.Add(new TextBlock
        {
            Text = "Paste a Chrome Web Store (or Edge Add-ons) link or ID. Or browse the store in a tab and press Add on the prompt that appears.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = subtle,
            Margin = new Thickness(0, 4, 0, 10),
        });

        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var input = new TextBox { Padding = new Thickness(6, 4, 6, 4), VerticalContentAlignment = VerticalAlignment.Center };
        var addBtn = MakeDialogButton("Add");
        addBtn.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(addBtn, 1);
        row.Children.Add(input);
        row.Children.Add(addBtn);
        top.Children.Add(row);

        var tools = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
        var storeBtn = MakeDialogButton("Open Chrome Web Store");
        var crxBtn = MakeDialogButton("Install .crx file…");
        var unpackedBtn = MakeDialogButton("Load unpacked…");
        var updateBtn = MakeDialogButton("Check for updates");
        foreach (var b in new[] { storeBtn, crxBtn, unpackedBtn, updateBtn })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            tools.Children.Add(b);
        }
        top.Children.Add(tools);
        _extStatusText = new TextBlock { Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(_extStatusText);
        root.Children.Add(top);

        var foot = new TextBlock
        {
            Text = "Extensions run in every Space (not in Private tabs). Toolbar icons are not shown by WebView2: use Popup / Options here. " +
                   "A popup opened here is its own page, so popups that act on \"the current tab\" may not see it.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = subtle,
            FontSize = 11,
            Margin = new Thickness(0, 8, 0, 0),
        };
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        _extListPanel = new StackPanel();
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _extListPanel });

        async Task AddFromInput()
        {
            string text = input.Text;
            string? id = ExtensionStore.ParseId(text);
            if (id == null)
            {
                SetExtStatus("That is not a store link or a 32-letter extension ID.");
                return;
            }
            input.Text = "";
            await InstallFromStorePageAsync(id, text.Contains("microsoftedge", StringComparison.OrdinalIgnoreCase) ? "edge" : "chrome");
        }
        addBtn.Click += async (_, _) => await AddFromInput();
        input.KeyDown += async (_, ke) =>
        {
            if (ke.Key != Key.Enter) return;
            ke.Handled = true;
            await AddFromInput();
        };
        storeBtn.Click += async (_, _) =>
        {
            await AddTabAsync("https://chromewebstore.google.com/");
            Activate();
        };
        crxBtn.Click += async (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Chrome extension (*.crx)|*.crx", Title = "Install extension package" };
            if (dlg.ShowDialog(win) != true) return;
            string file = dlg.FileName;
            await RunExtensionJobAsync("Installing " + Path.GetFileName(file) + "…", () => ExtensionStore.InstallFromCrxFileAsync(file));
        };
        unpackedBtn.Click += async (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Choose the extension folder (the one with manifest.json)" };
            if (dlg.ShowDialog(win) != true) return;
            string folder = dlg.FolderName;
            await RunExtensionJobAsync("Loading unpacked extension…", () => ExtensionStore.InstallUnpackedAsync(folder));
        };
        updateBtn.Click += async (_, _) =>
        {
            SetExtStatus("Checking for updates…");
            await UpdateExtensionsAsync(quiet: false);
        };

        win.Content = root;
        win.Closed += (_, _) =>
        {
            _extWindow = null;
            _extListPanel = null;
            _extStatusText = null;
        };
        _extWindow = win;
        RefreshExtensionsWindow();
        win.Show();
        FocusLater(input);
    }

    private void RefreshExtensionsWindow()
    {
        if (_extListPanel == null) return;
        var (_, fg, card, subtle) = DialogColors();
        _extListPanel.Children.Clear();
        if (_extErrors.TryGetValue("*", out var global))
            _extListPanel.Children.Add(new TextBlock { Text = global, Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });

        var list = ExtensionStore.Load().OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ToList();
        if (list.Count == 0)
        {
            _extListPanel.Children.Add(new TextBlock
            {
                Text = "No extensions yet. Popular picks: uBlock Origin Lite, Bitwarden, Dark Reader.",
                Foreground = subtle,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
            });
            return;
        }
        foreach (var rec in list) _extListPanel.Children.Add(BuildExtensionCard(rec, fg, card, subtle));
    }

    private FrameworkElement BuildExtensionCard(ExtensionRecord rec, Brush fg, Brush card, Brush subtle)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
        info.Children.Add(new TextBlock { Text = rec.Name, FontWeight = FontWeights.SemiBold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis });
        string src = rec.Source switch
        {
            "chrome" => "Chrome Web Store",
            "edge" => "Edge Add-ons",
            "crx" => ".crx file",
            "unpacked" => "unpacked",
            _ => rec.Source,
        };
        info.Children.Add(new TextBlock { Text = $"v{rec.Version} · {src} · {rec.EffectiveId}", FontSize = 11, Foreground = subtle, TextTrimming = TextTrimming.CharacterEllipsis });
        if (rec.Description.Length > 0)
            info.Children.Add(new TextBlock { Text = rec.Description, TextWrapping = TextWrapping.Wrap, FontSize = 12, MaxHeight = 48, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) });
        if (_extErrors.TryGetValue(rec.Id, out var err))
            info.Children.Add(new TextBlock { Text = "⚠ " + err, Foreground = Brushes.IndianRed, TextWrapping = TextWrapping.Wrap, FontSize = 11.5, Margin = new Thickness(0, 4, 0, 0) });
        grid.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(actions, 1);
        var toggle = new CheckBox { Content = "On", IsChecked = rec.Enabled, Foreground = fg, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        toggle.Click += async (_, _) =>
        {
            ExtensionStore.SetEnabled(rec.Id, toggle.IsChecked == true);
            await ResyncAllProfilesAsync();
            RefreshExtensionsWindow();
        };
        actions.Children.Add(toggle);
        if (rec.PopupPage.Length > 0)
        {
            var popupBtn = MakeDialogButton("Popup");
            popupBtn.Margin = new Thickness(0, 0, 6, 0);
            popupBtn.Click += (_, _) => OpenExtensionPage(rec, rec.PopupPage);
            actions.Children.Add(popupBtn);
        }
        if (rec.OptionsPage.Length > 0)
        {
            var optionsBtn = MakeDialogButton("Options");
            optionsBtn.Margin = new Thickness(0, 0, 6, 0);
            optionsBtn.Click += async (_, _) => await AddTabAsync(ExtUrl(rec, rec.OptionsPage));
            actions.Children.Add(optionsBtn);
        }
        var removeBtn = MakeDialogButton("Remove");
        removeBtn.Click += async (_, _) =>
        {
            var ok = MessageBox.Show(_extWindow ?? this, $"Remove {rec.Name}?", "Lemnis", MessageBoxButton.OKCancel, MessageBoxImage.Question);
            if (ok != MessageBoxResult.OK) return;
            _extErrors.Remove(rec.Id);
            if (rec.Id == ExtensionStore.UBlockLiteId) { _settings.BakedUBlockRemoved = true; QueueSave(); }
            if (rec.Id == _settings.PendingPasswordManagerId) { _settings.PendingPasswordManagerId = ""; QueueSave(); }
            ExtensionStore.Remove(rec.Id);
            await ResyncAllProfilesAsync();
            SetExtStatus($"Removed {rec.Name}");
            RefreshExtensionsWindow();
        };
        actions.Children.Add(removeBtn);
        grid.Children.Add(actions);

        return new Border
        {
            Background = card,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12),
            Margin = new Thickness(0, 0, 0, 8),
            Child = grid,
        };
    }

    /// <summary>Shows an extension page (popup) in a small window that shares the current Space's profile.</summary>
    private async void OpenExtensionPage(ExtensionRecord rec, string page)
    {
        var (bg, _, _, _) = DialogColors();
        var win = new Window
        {
            Title = rec.Name,
            Width = 420,
            Height = 600,
            Owner = _extWindow ?? this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Icon = Icon,
        };
        var wv = new WebView2();
        win.Content = wv;
        win.Closed += (_, _) => { try { wv.Dispose(); } catch { } };
        win.Show();
        try
        {
            var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? _settings.ActiveSpace);
            await wv.EnsureCoreWebView2Async(env);
            var core = wv.CoreWebView2;
            core.DocumentTitleChanged += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(core.DocumentTitle)) win.Title = core.DocumentTitle;
            };
            core.NewWindowRequested += (_, ne) =>
            {
                ne.Handled = true;
                if (!string.IsNullOrEmpty(ne.Uri)) _ = AddTabAsync(ne.Uri);
            };
            core.WindowCloseRequested += (_, _) => win.Close();
            core.Navigate(ExtUrl(rec, page));
        }
        catch (Exception ex)
        {
            win.Close();
            ShowToast("Could not open extension page: " + Trunc(ex.Message, 80));
        }
    }

    // ---------------------------------------------------------------- HTML fullscreen (video players)

    private bool _pageFullscreen;
    private WindowState _fsPrevState;
    private GridLength _fsPrevTopRow;
    private Thickness _fsPrevWebMargin;

    private void SetPageFullscreen(bool on)
    {
        if (on == _pageFullscreen) return;
        if (!on && _kioskActive) return;   // kiosk stays full screen (MainWindow.Kiosk.cs); ExitKiosk clears the flag first
        _pageFullscreen = on;
        if (on)
        {
            _fsPrevState = WindowState;
            _fsPrevTopRow = TopStripRow.Height;
            _fsPrevWebMargin = WebArea.Margin;
            if (WindowState != WindowState.Maximized) WindowState = WindowState.Maximized; // runs OnStateChanged first
            // hide chrome without touching saved settings
            SidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, null);
            Sidebar.Visibility = Visibility.Collapsed;
            SidebarColumn.MinWidth = 0;
            SidebarColumn.Width = new GridLength(0);
            SidebarSplitterCol.Width = new GridLength(0);
            SidebarSplitter.Visibility = Visibility.Collapsed;
            TitleBarBg.Visibility = Visibility.Collapsed;
            TopStripRow.Height = new GridLength(0);
            WebArea.Margin = new Thickness(0);
            Root.Margin = new Thickness(0);
        }
        else
        {
            TopStripRow.Height = _fsPrevTopRow;
            TitleBarBg.Visibility = Visibility.Visible;
            WebArea.Margin = _fsPrevWebMargin;
            if (WindowState != _fsPrevState) WindowState = _fsPrevState;  // OnStateChanged re-applies layout
            OnStateChanged(this, EventArgs.Empty);
        }
        RefreshBookmarkBar();
    }
}

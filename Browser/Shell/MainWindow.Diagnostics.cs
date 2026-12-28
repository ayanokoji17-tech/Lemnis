using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

// ">diag" (also >drm, >passkeys): reports runtime version, engine switches, extension errors,
// real RAM use of every WebView2 process, and runs live DRM + WebAuthn checks in a hidden page
// served from a virtual https host (EME and WebAuthn only work in secure contexts).
public partial class MainWindow
{
    private Window? _diagWindow;
    private const string DiagHost = "lemnis-check.example";

    private const string DiagnosticsPage = """
<!doctype html>
<html><head><meta charset="utf-8"><title>Lemnis engine check</title></head><body>
<script>
(async function () {
  var out = {};
  function err(e) { return 'no (' + ((e && (e.name || e.message)) || String(e)) + ')'; }
  function timeout(p) { return Promise.race([p, new Promise(function (r) { setTimeout(function () { r('timeout'); }, 6000); })]); }
  var cfg = {
    initDataTypes: ['cenc'],
    audioCapabilities: [{ contentType: 'audio/mp4; codecs="mp4a.40.2"' }],
    videoCapabilities: [{ contentType: 'video/mp4; codecs="avc1.42E01E"' }]
  };
  async function ks(name) {
    if (!navigator.requestMediaKeySystemAccess) return 'no API';
    try { var a = await navigator.requestMediaKeySystemAccess(name, [cfg]); await a.createMediaKeys(); return 'yes'; }
    catch (e) { return err(e); }
  }
  out.eme = navigator.requestMediaKeySystemAccess ? 'yes' : 'no';
  out.widevine = String(await timeout(ks('com.widevine.alpha')));
  out.playready = String(await timeout(ks('com.microsoft.playready.recommendation')));
  out.playreadyHw = String(await timeout(ks('com.microsoft.playready.recommendation.3000')));
  out.clearkey = String(await timeout(ks('org.w3.clearkey')));
  var ms = window.MediaSource;
  out.hevc = (ms && ms.isTypeSupported('video/mp4; codecs="hvc1.1.6.L93.B0"')) ? 'yes' : 'no';
  out.av1 = (ms && ms.isTypeSupported('video/mp4; codecs="av01.0.05M.08"')) ? 'yes' : 'no';
  var pkc = window.PublicKeyCredential;
  out.webauthn = pkc ? 'yes' : 'no';
  try { out.platformAuth = pkc ? ((await pkc.isUserVerifyingPlatformAuthenticatorAvailable()) ? 'yes (Windows Hello)' : 'no') : 'no'; } catch (e) { out.platformAuth = err(e); }
  try { out.conditional = (pkc && pkc.isConditionalMediationAvailable) ? ((await pkc.isConditionalMediationAvailable()) ? 'yes' : 'no') : 'not supported'; } catch (e) { out.conditional = err(e); }
  try { out.caps = (pkc && pkc.getClientCapabilities) ? JSON.stringify(await pkc.getClientCapabilities()) : 'n/a'; } catch (e) { out.caps = err(e); }
  out.ua = navigator.userAgent;
  window.chrome.webview.postMessage(JSON.stringify(out));
})();
</script>
</body></html>
""";

    private async Task RunDiagnosticsAsync()
    {
        if (_diagWindow != null)
        {
            _diagWindow.Activate();
            return;
        }
        var (bg, fg, card, _) = DialogColors();
        var win = new Window
        {
            Title = "Engine check · Lemnis",
            Width = 660,
            Height = 700,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Foreground = fg,
            Icon = Icon,
            FontFamily = FontFamily,
        };
        var root = new DockPanel { Margin = new Thickness(16) };

        var buttons = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        var rerun = MakeDialogButton("Run again");
        var copy = MakeDialogButton("Copy report");
        var passkey = MakeDialogButton("Try a passkey (webauthn.io)");
        var drm = MakeDialogButton("Try DRM video (Bitmovin)");
        foreach (var b in new[] { rerun, copy, passkey, drm })
        {
            b.Margin = new Thickness(0, 0, 8, 6);
            buttons.Children.Add(b);
        }
        root.Children.Add(buttons);

        // WebView2 is an HWND: it must be in a visible window to start, so the probe is 1 px.
        var probe = new WebView2 { Width = 1, Height = 1, HorizontalAlignment = HorizontalAlignment.Left };
        DockPanel.SetDock(probe, Dock.Bottom);
        root.Children.Add(probe);

        var box = new TextBox
        {
            IsReadOnly = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = card,
            Foreground = fg,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(10),
        };
        root.Children.Add(box);
        win.Content = root;

        win.Closed += (_, _) =>
        {
            _diagWindow = null;
            try { probe.Dispose(); } catch { }
        };
        rerun.Click += async (_, _) => await FillDiagnosticsAsync(box, probe);
        copy.Click += (_, _) => { try { Clipboard.SetText(box.Text); } catch { } };
        passkey.Click += async (_, _) => await AddTabAsync("https://webauthn.io/");
        drm.Click += async (_, _) => await AddTabAsync("https://bitmovin.com/demos/drm");

        _diagWindow = win;
        win.Show();
        await FillDiagnosticsAsync(box, probe);
    }

    private async Task FillDiagnosticsAsync(TextBox box, WebView2 probe)
    {
        var sb = new StringBuilder();
        box.Text = "Running checks…";
        sb.AppendLine("QUIET BROWSER ENGINE CHECK   " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
        sb.AppendLine();
        sb.AppendLine("App version       " + (Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?"));
        string runtime;
        try { runtime = CoreWebView2Environment.GetAvailableBrowserVersionString(); }
        catch (Exception ex) { runtime = "NOT FOUND (" + ex.Message + ")"; }
        sb.AppendLine("WebView2 runtime  " + runtime);
        sb.AppendLine("WebView2 SDK      " + (typeof(CoreWebView2).Assembly.GetName().Version?.ToString() ?? "?"));
        sb.AppendLine("Profiles          " + (_isolationActive ? "one per Space (more RAM)" : "one shared profile (lowest RAM)"));
        string args = BuildBrowserArguments();
        sb.AppendLine("Engine switches   " + (args.Length == 0 ? "(none)" : args)
                      + (_engineFallback ? "   [REJECTED by runtime: running plain engine]" : ""));
        sb.AppendLine("Extensions        " + (_settings.ExtensionsEnabled ? $"on · {ExtensionStore.Load().Count} installed" : "off"));
        foreach (var kv in _extErrors) sb.AppendLine("   ! " + kv.Key + ": " + kv.Value);
        sb.AppendLine();
        AppendMemoryReport(sb);
        sb.AppendLine();
        box.Text = sb + "Running web checks (DRM, passkeys)…";
        sb.Append(await RunWebProbeAsync(probe));
        box.Text = sb.ToString();
    }

    private void AppendMemoryReport(StringBuilder sb)
    {
        long workingSet = 0, privateBytes = 0;
        int count = 0;
        var kinds = new Dictionary<string, int>();
        void Add(int pid, string kind)
        {
            try
            {
                using var p = Process.GetProcessById(pid);
                workingSet += p.WorkingSet64;
                privateBytes += p.PrivateMemorySize64;
                count++;
                kinds[kind] = kinds.GetValueOrDefault(kind) + 1;
            }
            catch
            {
                // process exited
            }
        }

        Add(Environment.ProcessId, "App");
        foreach (var task in _envCache.Values)
        {
            if (!task.IsCompletedSuccessfully) continue;
            try
            {
                foreach (var info in task.Result.GetProcessInfos()) Add(info.ProcessId, info.Kind.ToString());
            }
            catch
            {
                // older runtime
            }
        }
        sb.AppendLine($"MEMORY            {count} processes · {workingSet / 1048576} MB working set · {privateBytes / 1048576} MB private");
        sb.AppendLine("                  " + string.Join(" · ", kinds.Select(k => $"{k.Value}× {k.Key}")));
        var tabs = AllTabsForEngine().ToList();
        sb.AppendLine($"Tabs              {tabs.Count} total · {tabs.Count(t => t.View.CoreWebView2 != null && !t.Suspended)} awake · {tabs.Count(t => t.Suspended)} asleep/unloaded");
    }

    private async Task<string> RunWebProbeAsync(WebView2 probe)
    {
        try
        {
            string folder = Path.Combine(BrowserSettings.DataDir, "diag");
            Directory.CreateDirectory(folder);
            await File.WriteAllTextAsync(Path.Combine(folder, "check.html"), DiagnosticsPage);
            if (probe.CoreWebView2 == null)
            {
                var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? _settings.ActiveSpace);
                await probe.EnsureCoreWebView2Async(env);
                probe.CoreWebView2!.SetVirtualHostNameToFolderMapping(DiagHost, folder, CoreWebView2HostResourceAccessKind.Allow);
            }
            var core = probe.CoreWebView2!;
            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            EventHandler<CoreWebView2WebMessageReceivedEventArgs> handler = (_, me) =>
            {
                try { tcs.TrySetResult(me.TryGetWebMessageAsString()); }
                catch { tcs.TrySetResult("{}"); }
            };
            core.WebMessageReceived += handler;
            core.Navigate($"https://{DiagHost}/check.html?t={DateTime.Now.Ticks}");
            var done = await Task.WhenAny(tcs.Task, Task.Delay(25000));
            core.WebMessageReceived -= handler;
            if (done != tcs.Task) return "WEB CHECKS timed out.";
            return FormatWebProbe(await tcs.Task);
        }
        catch (Exception ex)
        {
            return "WEB CHECKS failed: " + ex.Message;
        }
    }

    private static string FormatWebProbe(string json)
    {
        Dictionary<string, string> r;
        try { r = JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new(); }
        catch { return "WEB CHECKS returned: " + json; }
        string G(string k) => r.TryGetValue(k, out var v) ? v : "?";
        bool Yes(string k) => G(k).StartsWith("yes", StringComparison.OrdinalIgnoreCase);

        var sb = new StringBuilder();
        sb.AppendLine("DRM (Encrypted Media Extensions)");
        sb.AppendLine("  EME API             " + G("eme"));
        sb.AppendLine("  Widevine            " + G("widevine"));
        sb.AppendLine("  PlayReady           " + G("playready"));
        sb.AppendLine("  PlayReady HW (3000) " + G("playreadyHw"));
        sb.AppendLine("  ClearKey            " + G("clearkey"));
        sb.AppendLine("  HEVC / AV1          " + G("hevc") + " / " + G("av1"));
        sb.AppendLine();
        sb.AppendLine("PASSKEYS (WebAuthn)");
        sb.AppendLine("  WebAuthn API        " + G("webauthn"));
        sb.AppendLine("  Platform (Hello)    " + G("platformAuth"));
        sb.AppendLine("  Passkey autofill    " + G("conditional"));
        sb.AppendLine("  Capabilities        " + G("caps"));
        sb.AppendLine();
        sb.AppendLine("USER AGENT");
        sb.AppendLine("  " + G("ua"));
        sb.AppendLine();
        sb.AppendLine("WHAT THIS MEANS");
        bool wv = Yes("widevine"), pr = Yes("playready") || Yes("playreadyHw");
        if (wv && pr)
            sb.AppendLine("  Widevine and PlayReady both answer: Netflix, Prime Video, Disney+, Spotify etc. should play.");
        else if (pr)
            sb.AppendLine("  PlayReady works, Widevine does not. Services that offer PlayReady to Edge (e.g. Netflix) should play; " +
                          "Widevine-only sites will not. Opening Microsoft Edge once lets Windows fetch the Widevine component; " +
                          "restart Lemnis and run this check again.");
        else if (wv)
            sb.AppendLine("  Widevine works: most streaming sites should play (often capped at 720p-1080p).");
        else
            sb.AppendLine("  No DRM system answered. Update the WebView2 runtime (and install the Media Feature Pack on Windows N), then re-run.");
        if (Yes("webauthn") && Yes("platformAuth"))
            sb.AppendLine("  Passkeys work through Windows Hello, phones (QR) and security keys.");
        else if (Yes("webauthn"))
            sb.AppendLine("  WebAuthn works but Windows Hello is not set up: phone (QR) and security-key passkeys still work.");
        else
            sb.AppendLine("  WebAuthn is not available in this runtime: update the WebView2 runtime.");
        return sb.ToString();
    }
}

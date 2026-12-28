using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Page speed (0.14.17). Opts the app and every engine process out of Windows power throttling (EcoQoS), which can park
// WebView2 renderers on slow cores because the foreground window belongs to this app, not to msedgewebview2.exe.
// ">speed" shows what could be slowing pages on this PC. Skipped in bench mode so A/B comparison stays clean.
public partial class MainWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct PowerThrottling { public uint Version, ControlMask, StateMask; }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref PowerThrottling info, int size);

    private static void FullSpeed(Process p)
    {
        var state = new PowerThrottling { Version = 1, ControlMask = 1, StateMask = 0 };   // execution speed: never throttle
        SetProcessInformation(p.Handle, 4 /* ProcessPowerThrottling */, ref state, Marshal.SizeOf<PowerThrottling>());
        if (p.PriorityClass is ProcessPriorityClass.Idle or ProcessPriorityClass.BelowNormal)
            p.PriorityClass = ProcessPriorityClass.Normal;
    }

    private void WireSpeed(CoreWebView2 core)
    {
        if (RunFlags.Bench) return;
        void Boost()
        {
            try
            {
                using (var me = Process.GetCurrentProcess()) FullSpeed(me);
                foreach (var info in core.Environment.GetProcessInfos())
                    try { using var p = Process.GetProcessById(info.ProcessId); FullSpeed(p); }
                    catch { /* process ended, or its sandbox refuses access */ }
            }
            catch { /* older runtime */ }
        }
        Boost();
        core.NavigationStarting += (_, _) => Boost();
        core.NavigationCompleted += (_, _) => Boost();
    }

    private async Task ShowSpeedReportAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) { ShowToast("Open a web page first, then type >speed"); return; }
        try
        {
            string page = await core.ExecuteScriptAsync(
                "(function(){var g=document.createElement('canvas').getContext('webgl'),d=g&&g.getExtension('WEBGL_debug_renderer_info');" +
                "var t=performance.now(),x=0;for(var i=0;i<1e8;i++){x=(x+i)|0}" +
                "return 'Graphics: '+(d?g.getParameter(d.UNMASKED_RENDERER_WEBGL):'unavailable')+' | CPU threads: '+navigator.hardwareConcurrency+" +
                "' | JavaScript loop: '+Math.round(performance.now()-t)+' ms'})()");
            var lines = new List<string> { page.Trim('"'), "Engine: " + core.Environment.BrowserVersionString,
                "Switches: " + (RunFlags.Bench ? "(bench mode, none)" : BuildBrowserArguments()) };
            if (_engineFallback) lines.Add("WARNING: the engine rejected the switches and started plain");
            foreach (var info in core.Environment.GetProcessInfos())
                try { using var p = Process.GetProcessById(info.ProcessId); lines.Add($"{info.Kind}: priority {p.PriorityClass}"); }
                catch { lines.Add($"{info.Kind}: priority not readable"); }
            try
            {
                foreach (var x in await core.Profile.GetBrowserExtensionsAsync())
                    if (x.IsEnabled) lines.Add("Extension: " + x.Name);
            }
            catch { lines.Add("Extensions: none"); }
            MessageBox.Show(this, string.Join("\n", lines), "Speed report (Ctrl+C copies)");
        }
        catch (Exception ex) { ShowToast("Speed report failed: " + ex.Message); }
    }
}

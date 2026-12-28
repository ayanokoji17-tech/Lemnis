using System.Diagnostics;
using System.IO;

namespace Lemnis;

/// <summary>
/// Writes %LOCALAPPDATA%\Lemnis\startup.log: how many seconds after the process started each startup
/// step finished. Overwritten on every launch, stops after 60 lines. Paste it when startup feels slow.
/// (Time spent by `dotnet run` compiling is NOT in it: that happens before the process exists.)
/// </summary>
/// <summary>
/// `dotnet run -- --bench` (or set QB_BENCH=1) starts a plain engine for speed tests (Speedometer, JetStream):
/// no extensions, no ad filter, no injected scripts, no low-memory switches. If the score is much higher
/// than in a normal run, Lemnis's own add-ons are the cause; if it is the same, it is the machine / engine.
/// </summary>
public static class RunFlags
{
    public static readonly bool Bench =
        Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--bench", StringComparison.OrdinalIgnoreCase))
        || Environment.GetEnvironmentVariable("QB_BENCH") == "1";

    /// <summary>Profile chosen with --profile=Name (or env QB_PROFILE); "" = the Default profile (0.14.59).</summary>
    public static readonly string ProfileName = FindProfile();

    public static string CleanProfileName(string? raw)
    {
        string n = System.Text.RegularExpressions.Regex.Replace(raw ?? "", @"[^A-Za-z0-9 _\-]", "").Trim();
        if (n.Length > 30) n = n.Substring(0, 30).Trim();
        return string.Equals(n, "Default", StringComparison.OrdinalIgnoreCase) ? "" : n;
    }

    /// <summary>--guest: a throwaway profile in a temp folder that is deleted when the window closes (0.14.65).</summary>
    public static readonly bool IsGuest =
        Environment.GetCommandLineArgs().Any(a => string.Equals(a, "--guest", StringComparison.OrdinalIgnoreCase));

    public static readonly string GuestId = Guid.NewGuid().ToString("N").Substring(0, 8);

    public static string GuestDir => System.IO.Path.Combine(System.IO.Path.GetTempPath(), "LemnisGuest-" + GuestId);

    private static string FindProfile()
    {
        if (IsGuest) return "Guest" + GuestId;   // unique single-instance lock and pipe per guest window
        foreach (var a in Environment.GetCommandLineArgs())
            if (a.StartsWith("--profile=", StringComparison.OrdinalIgnoreCase))
                return CleanProfileName(a.Substring(10).Trim('"'));
        return CleanProfileName(Environment.GetEnvironmentVariable("QB_PROFILE"));
    }
}

public static class StartupLog
{
    private static readonly object Gate = new();
    private static readonly string PathName = System.IO.Path.Combine(BrowserSettings.DataDir, "startup.log");
    private static DateTime _t0 = DateTime.Now;
    private static int _lines;
    private static bool _started;

    public static void Mark(string what)
    {
        try
        {
            lock (Gate)
            {
                if (_lines >= 60) return;
                if (!_started)
                {
                    _started = true;
                    try { _t0 = Process.GetCurrentProcess().StartTime; } catch { _t0 = DateTime.Now; }
                    Directory.CreateDirectory(BrowserSettings.DataDir);
                    File.WriteAllText(PathName, "Lemnis startup (seconds since the process started)\r\n");
                }
                _lines++;
                File.AppendAllText(PathName, $"{(DateTime.Now - _t0).TotalSeconds,7:0.00}s  {what}\r\n");
            }
        }
        catch { /* logging must never break startup */ }
    }
}

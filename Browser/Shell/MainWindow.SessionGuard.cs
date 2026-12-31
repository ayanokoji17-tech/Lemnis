using System.IO;
using System.Text.Json;
using System.Windows.Threading;

namespace Lemnis;

// Session safety (100% local, never records Private or Guest tabs/URLs):
// - closing any window remembers its non-private URLs in Settings.ClosedWindows (survives restarts, max 10)
// - a 30-second snapshot of non-private open tabs across all open windows is written to session-snapshot.json
// - clean exit writes clean-exit.marker and removes the snapshot; if Lemnis starts with no marker and a non-empty
//   snapshot, the previous shutdown was a crash / force-close and the user is offered one-click restore.
public partial class MainWindow
{
    public sealed class SessionSnapshotWindow
    {
        public List<string> Urls { get; set; } = new();
    }

    public sealed class SessionSnapshotFile
    {
        public DateTime SavedAtUtc { get; set; } = DateTime.UtcNow;
        public List<SessionSnapshotWindow> Windows { get; set; } = new();
    }

    private static string SnapshotFilePath => Path.Combine(BrowserSettings.DataDir, "session-snapshot.json");
    private static string CleanMarkerPath => Path.Combine(BrowserSettings.DataDir, "clean-exit.marker");
    private static DispatcherTimer? _snapshotTimer;
    private List<string> _closingTabUrls = new();

    private List<string> NonPrivateWindowUrls()
    {
        if (RunFlags.IsGuest) return new List<string>();
        var urls = new List<string>();
        foreach (var sp in _spaces)
            foreach (var t in sp.Tabs)
            {
                if (t.IsPrivate || t.Closed || string.IsNullOrWhiteSpace(t.Url)) continue;
                if (IsStartPageUrl(t.Url) || t.Url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) continue;
                urls.Add(t.Url);
            }
        return urls;
    }

    private void WireWindowSessionCapture()
    {
        Closing += (_, e) =>
        {
            if (e.Cancel) return;   // ExitClear postpones the close; the second Closing will capture for real
            try { _closingTabUrls = NonPrivateWindowUrls(); } catch { }
        };
        Closed += (_, _) => OnWindowClosedSessionCapture();
    }

    private void OnWindowClosedSessionCapture()
    {
        if (RunFlags.IsGuest || _closingTabUrls.Count == 0) return;
        try
        {
            bool lastWindow = AllWindows.Count == 0;   // OnWindowRemoved ran first (registered earlier in ctor)
            if (!lastWindow || _closingTabUrls.Count > 0)
            {
                // Don't clutter ClosedWindows with a restored "Continue where I left off" session of the last window
                // unless the user closes a window while other windows stay open; closed windows are most useful then.
                if (!lastWindow || _closingTabUrls.Count > 1)
                    NoteClosedWindow(_closingTabUrls);
            }
            SaveNow();
        }
        catch { }

        if (AllWindows.Count == 0)
        {
            try
            {
                Directory.CreateDirectory(BrowserSettings.DataDir);
                File.WriteAllText(CleanMarkerPath, DateTime.UtcNow.ToString("O"));
                if (File.Exists(SnapshotFilePath)) File.Delete(SnapshotFilePath);
            }
            catch { }
        }
    }

    private void InitSessionGuardStartup()
    {
        if (!_isPrimaryOwner || RunFlags.IsGuest) return;
        try
        {
            bool cleanExit = File.Exists(CleanMarkerPath);
            // Remove the marker right away: if this process is killed later, no marker will exist.
            if (cleanExit) File.Delete(CleanMarkerPath);
            Directory.CreateDirectory(BrowserSettings.DataDir);
            if (cleanExit)
            {
                // Clean close already cleared or superseded the snapshot.
                if (File.Exists(SnapshotFilePath) && !File.Exists(CleanMarkerPath))
                {
                    // keep snapshot only if ContinueWhereLeftOff needs it? No: clean exit intentionally clears session snapshot.
                    File.Delete(SnapshotFilePath);
                }
            }

            SessionSnapshotFile? snap = null;
            if (File.Exists(SnapshotFilePath))
            {
                try { snap = JsonSerializer.Deserialize<SessionSnapshotFile>(File.ReadAllText(SnapshotFilePath)); }
                catch { snap = null; }
            }

            bool promptForCrash = !cleanExit && _settings.SessionCrashRestorePrompt && snap != null && snap.Windows.Any(w => w.Urls.Count > 0);
            bool restoreExtraForContinue = _settings.ContinueWhereLeftOff && snap != null && snap.Windows.Count > 1;

            if (promptForCrash && snap != null)
            {
                var captured = snap;
                ShowToast("Lemnis closed unexpectedly last time. Restore those tabs?", () =>
                {
                    _ = RestoreSessionSnapshotAsync(captured, includeExtraWindows: true);
                }, "Restore", 14);
            }
            else if (restoreExtraForContinue && snap != null)
            {
                // "Continue where I left off" restores the primary Space via SavedTabs; also reopen extra windows' tabs.
                var extra = snap.Windows.Skip(1).Where(w => w.Urls.Count > 0).ToList();
                foreach (var w in extra)
                {
                    string first = w.Urls[0];
                    if (_spaces.Any(s => s.SavedTabs.Any(st => st.Url == first) || s.Tabs.Any(t => t.Url == first))) continue;
                    OpenNewWindow(first, w.Urls.Skip(1).ToList());
                }
            }

            WriteSessionSnapshotNow();   // baseline snapshot for this run

            _snapshotTimer ??= new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
            _snapshotTimer.Tick -= SnapshotTimer_Tick;
            _snapshotTimer.Tick += SnapshotTimer_Tick;
            _snapshotTimer.Start();
        }
        catch { }
    }

    private static void SnapshotTimer_Tick(object? sender, EventArgs e)
    {
        if (RunFlags.IsGuest) return;
        WriteSessionSnapshotNow();
    }

    private static void WriteSessionSnapshotNow()
    {
        if (RunFlags.IsGuest) return;
        try
        {
            var file = new SessionSnapshotFile { SavedAtUtc = DateTime.UtcNow };
            foreach (var w in AllWindows.ToList())
            {
                if (w.IsClosedForSnapshot()) continue;
                var urls = w.NonPrivateWindowUrls();
                if (urls.Count > 0) file.Windows.Add(new SessionSnapshotWindow { Urls = urls });
            }
            if (file.Windows.Count == 0)
            {
                if (File.Exists(SnapshotFilePath)) File.Delete(SnapshotFilePath);
                return;
            }
            Directory.CreateDirectory(BrowserSettings.DataDir);
            string tmp = SnapshotFilePath + "." + Environment.ProcessId + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(file));
            File.Move(tmp, SnapshotFilePath, true);
        }
        catch { }
    }

    private bool IsClosedForSnapshot() => !IsLoaded || Dispatcher.HasShutdownStarted;

    private async Task RestoreSessionSnapshotAsync(SessionSnapshotFile snap, bool includeExtraWindows)
    {
        try
        {
            var existing = new HashSet<string>(_spaces.SelectMany(s => s.Tabs).Select(t => t.Url), StringComparer.OrdinalIgnoreCase);
            var allUrls = new List<string>();
            foreach (var w in snap.Windows)
                foreach (var u in w.Urls)
                    if (!existing.Contains(u) && !allUrls.Contains(u, StringComparer.OrdinalIgnoreCase))
                        allUrls.Add(u);

            if (allUrls.Count == 0) { ShowToast("Those tabs are already open"); return; }
            int opened = 0;
            foreach (var u in allUrls.Take(60))
            {
                await AddTabAsync(u, null, activate: false);
                opened++;
            }
            ShowToast($"Restored {opened} tab{(opened == 1 ? "" : "s")} from the session snapshot");
        }
        catch { }
    }

    private void AddSessionGuardSettingsRows()
    {
        AddRow("Tabs", "sessions", "Session safety", "\uE8D2", "\uE72C",
            "Offer to restore tabs after a crash", "Keeps a local 30-second snapshot of non-private open tabs in your profile folder and offers to restore them only if Lemnis did not close cleanly. Private and Guest tabs are never snapshotted.",
            SettingCheck(() => _settings.SessionCrashRestorePrompt, v => _settings.SessionCrashRestorePrompt = v),
            extraWords: "crash restore session recovery continue tabs reopen snapshot");

        var snapBtn = MakeDialogButton("Save snapshot now");
        snapBtn.Click += (_, _) => { WriteSessionSnapshotNow(); ShowToast("Session snapshot saved locally"); };
        AddRow("Tabs", "sessions", "Session safety", "\uE8D2", "\uE74E",
            "Session snapshot", "Snapshots stay on this PC only (never synced to a server) and are deleted on clean exit.",
            snapBtn, extraWords: "snapshot save tabs session backup local");
    }
}

using System.Diagnostics;
using System.IO;

namespace Lemnis;

// Download protection (0.14.104, queue 7 item 80). Settings > Privacy > "Scan downloads with Windows Security" (default on).
// When a download finishes: (1) risky file types (programs, installers, scripts, shortcuts, disk images, Office macro files) get a
// warning toast "Only open it if you trust the site"; (2) the file is scanned with Microsoft Defender's command line
// (%ProgramFiles%\Windows Defender\MpCmdRun.exe -Scan -ScanType 3 -File <path> -DisableRemediation) in a hidden background process,
// at most 2 minutes. Exit code 0 = clean (nothing shown), 2 = threat found: the entry is
// marked "Blocked: threat found" and a toast says so; Defender itself decides to quarantine. If Defender is missing or disabled
// (third-party antivirus) nothing happens. Nothing is uploaded: the scan is local. UNVERIFIED on Windows (exit codes assumed).
public partial class MainWindow
{
    private static readonly HashSet<string> RiskyExt = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".appx", ".bat", ".cmd", ".com", ".scr", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".jar",
        ".lnk", ".iso", ".img", ".reg", ".hta", ".cpl", ".docm", ".xlsm", ".pptm", ".dll", ".apk",
    };

    private async Task ScanDownloadAsync(DownloadEntry entry)
    {
        if (!_settings.ScanDownloads || RunFlags.Bench) return;
        string path = PathOf(entry);
        try
        {
            if (!File.Exists(path)) return;
            string ext = Path.GetExtension(path);
            if (RiskyExt.Contains(ext))
                ShowToast($"{Path.GetFileName(path)} can run code. Only open it if you trust the site", seconds: 8);

            string exe = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender", "MpCmdRun.exe");
            if (!File.Exists(exe)) return;
            var psi = new ProcessStartInfo(exe, $"-Scan -ScanType 3 -File \"{path}\" -DisableRemediation")
            {
                UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true, RedirectStandardError = true,
            };
            using var p = Process.Start(psi);
            if (p == null) return;
            var exited = Task.Run(() => p.WaitForExit(120000));
            if (!await exited) { try { p.Kill(); } catch { } return; }
            if (p.ExitCode == 2)
            {
                entry.Status = "Blocked: threat found";
                QueueSave();
                _refreshDownloadsWindow?.Invoke();
                ShowToast($"Windows Security found a threat in {Path.GetFileName(path)}. Do not open it", seconds: 12);
            }
        }
        catch { }
    }
}

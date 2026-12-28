using System.Diagnostics;
using System.IO;

namespace Lemnis;

// Guest mode (0.14.65): page menu "New guest window" and >guest start another Lemnis process with --guest. A guest has
// its own empty settings, history, cookies and logins in %TEMP%\LemnisGuest-<id> (no extensions
// setup from your profile) and NOTHING of it is kept: when the guest window closes a hidden command waits a few seconds
// (the engine still holds files) and deletes the folder. Leftover guest folders older than a day are removed whenever a guest
// is started. The guest window title says so. Nothing in the main window changes. If the PC loses power while a guest window
// is open, the folder is cleaned up at the next guest start (after a day).
public partial class MainWindow
{
    private void StartGuestWindow()
    {
        try
        {
            foreach (var d in Directory.GetDirectories(Path.GetTempPath(), "LemnisGuest-*"))
                try { if (Directory.GetLastWriteTime(d) < DateTime.Now.AddDays(-1)) Directory.Delete(d, true); } catch { }
        }
        catch { }
        if (LaunchSelf("--guest")) ShowToast("Starting a guest window…");
    }

    private void WireGuestCleanup()
    {
        if (!RunFlags.IsGuest) return;
        Closed += (_, _) =>
        {
            if (AllWindows.Count > 0) return;   // another guest window is still open
            try
            {
                string dir = RunFlags.GuestDir;
                var psi = new ProcessStartInfo("cmd.exe", "/c ping -n 6 127.0.0.1 >nul & rmdir /s /q \"" + dir + "\"")
                { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                Process.Start(psi);
            }
            catch { }
        };
    }
}

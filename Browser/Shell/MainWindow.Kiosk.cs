using System.Windows.Input;

namespace Lemnis;

// Kiosk mode (0.14.97, queue 6 item 75, last item). Start with  Lemnis.exe --kiosk [address]  (also forwarded to an already
// running window as qbcmd:kiosk), or page menu "Kiosk mode" / >kiosk. The window goes full screen over the taskbar (the same
// SetPageFullscreen as F11, MainWindow.Extensions.cs: no sidebar, no tabs, no address bar, no window buttons), and a page leaving
// HTML full screen no longer drops back to the normal window. Leave with Esc twice within 1.5 seconds (works while the page has
// focus too: the injected page script posts {type:'esc'}), F11, or close the window with Alt+F4. A toast says so for 4 seconds.
// Keyboard shortcuts such as Ctrl+T / Ctrl+L still work (invisibly); this is a display mode, not a lock-down. Nothing is saved:
// kiosk is never remembered, the next start is normal unless --kiosk is given again. UNVERIFIED on Windows.
public partial class MainWindow
{
    private bool _kioskActive;
    private DateTime _kioskLastEsc = DateTime.MinValue;

    private void EnterKiosk()
    {
        if (_kioskActive) return;
        _kioskActive = true;
        _kioskLastEsc = DateTime.MinValue;
        SetPageFullscreen(true);
        ShowToast("Kiosk mode. Press Esc twice to leave", seconds: 4);
    }

    private void ExitKiosk()
    {
        if (!_kioskActive) return;
        _kioskActive = false;
        _kioskLastEsc = DateTime.MinValue;
        SetPageFullscreen(false);
        ShowToast("Kiosk mode off", seconds: 2);
    }

    /// <summary>Called for every Esc press (WPF or page). True = the second press, kiosk was left.</summary>
    private bool KioskEscape()
    {
        if (!_kioskActive) return false;
        var now = DateTime.UtcNow;
        double ms = (now - _kioskLastEsc).TotalMilliseconds;
        if (ms < 120) return false;                    // same key press seen by both paths
        if (ms <= 1500) { ExitKiosk(); return true; }
        _kioskLastEsc = now;
        return false;
    }

    // F11 inside kiosk mode leaves kiosk mode too (called from ToggleWindowFullscreen)
    private bool KioskHandleF11()
    {
        if (!_kioskActive) return false;
        ExitKiosk();
        return true;
    }
}

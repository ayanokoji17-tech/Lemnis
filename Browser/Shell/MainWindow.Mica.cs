using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;

namespace Lemnis;

// Real Mica ("Glass") backdrop. Three things must all be true for Windows to draw Mica behind the page:
//  1. the DWM frame is extended into the client area (WindowChrome.GlassFrameThickness = -1),
//  2. the HwndSource composition target is transparent (otherwise WPF paints an opaque background over it),
//  3. a backdrop is requested: DWMWA_SYSTEMBACKDROP_TYPE (38) on build 22621+, the older DWMWA_MICA_EFFECT (1029) on 22000-22620.
// The immersive dark-mode flag (20) is set from the shell colour so Mica is not tinted wrongly on dark themes.
// Windows 10 has no Mica at all: the Glass checkbox says so (SettingsCheckChanged) and the shell stays opaque.
// Never run on Windows by the author of this change (no dotnet in the sandbox): the first Windows build must be checked by eye.
public partial class MainWindow
{
    private const int DwmaUseImmersiveDarkMode = 20;
    private const int DwmaSystemBackdropType = 38;
    private const int DwmaMicaEffectOld = 1029;

    private bool _shellIsDark;   // set by ApplyTheme / ApplySearchStyle from the final shell colour

    private static int WinBuild => Environment.OSVersion.Version.Build;

    /// <summary>True on Windows 11 (build 22000 or newer), the first Windows with Mica.</summary>
    internal static bool MicaSupported => WinBuild >= 22000;

    /// <summary>Glass is switched on AND this Windows can show it. Used for the translucent shell alpha.</summary>
    private bool GlassOn => _settings.GlassWindow && MicaSupported;

    /// <summary>Applies (or removes) the Mica backdrop. Safe to call any time; does nothing before the window handle exists.</summary>
    private bool ApplyGlassBackdrop()
    {
        try
        {
            if (PresentationSource.FromVisual(this) is not HwndSource src || src.Handle == IntPtr.Zero) return false;
            bool want = GlassOn;
            IntPtr hwnd = src.Handle;

            int dark = _shellIsDark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, DwmaUseImmersiveDarkMode, ref dark, sizeof(int));

            if (WinBuild >= 22621)
            {
                int type = want ? 2 : 1;   // 2 = DWMSBT_MAINWINDOW (Mica), 1 = DWMSBT_NONE
                DwmSetWindowAttribute(hwnd, DwmaSystemBackdropType, ref type, sizeof(int));
            }
            else if (WinBuild >= 22000)
            {
                int on = want ? 1 : 0;     // Windows 11 21H2: the undocumented Mica switch
                DwmSetWindowAttribute(hwnd, DwmaMicaEffectOld, ref on, sizeof(int));
            }

            if (src.CompositionTarget != null)
                src.CompositionTarget.BackgroundColor = want ? Colors.Transparent : SystemColors.WindowColor;

            var chrome = WindowChrome.GetWindowChrome(this);
            if (chrome != null)
                chrome.GlassFrameThickness = want ? new Thickness(-1) : new Thickness(0);

            return want;
        }
        catch { return false; }
    }
}

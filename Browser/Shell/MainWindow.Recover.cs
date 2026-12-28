using System.Windows;
using System.Windows.Threading;

namespace Lemnis;

// Fix for the "black new tab after Alt+Tab / virtual desktop (Space) switch" bug.
//
// Cause (airspace): a blank tab shows the start page as a WPF overlay while WebArea (the WebView2 HWND)
// is hidden. The blank tab's WebView2 has never navigated, so it paints a black surface. When Windows
// re-activates the window (Alt+Tab, Win+Tab, virtual desktop switch, restore from minimise) the HWND can
// come back on top of the overlay and the user sees that black surface.
//
// Fix, three layers:
//  1. the active tab's WebView2 is itself collapsed while an overlay is open (not only its parent WebArea),
//  2. every WebView2 gets the theme surface colour as DefaultBackgroundColor, so even if it ever shows,
//     it is never black (see EnsureTabInitAsync),
//  3. on window re-activation the overlay/WebView2 state is re-asserted (RecoverDisplay), twice:
//     once when the UI is idle and once ~250 ms later, because WebView2 can re-show itself late.
public partial class MainWindow
{
    private DispatcherTimer? _recoverTimer;

    private void WireDisplayRecovery()
    {
        Activated += (_, _) => ScheduleRecoverDisplay();
        IsVisibleChanged += (_, _) => ScheduleRecoverDisplay();
        SizeChanged += (_, _) => { if (AnyOverlayOpen()) HideWebViewWhileOverlay(); };

        // lock / unlock, remote desktop, monitor change: DWM drops and rebuilds window surfaces
        Microsoft.Win32.SystemEvents.SessionSwitch += OnSessionSwitch;
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Closed += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.SessionSwitch -= OnSessionSwitch;
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        };
    }

    private void OnSessionSwitch(object? s, Microsoft.Win32.SessionSwitchEventArgs e) =>
        Dispatcher.BeginInvoke(new Action(ScheduleRecoverDisplay));

    private void OnDisplayChanged(object? s, EventArgs e) =>
        Dispatcher.BeginInvoke(new Action(ScheduleRecoverDisplay));

    private void ScheduleRecoverDisplay()
    {
        if (!_ready) return;
        Dispatcher.BeginInvoke(new Action(RecoverDisplay), DispatcherPriority.ApplicationIdle);
        _recoverTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _recoverTimer.Tick -= OnRecoverTimer;
        _recoverTimer.Tick += OnRecoverTimer;
        _recoverTimer.Stop();
        _recoverTimer.Start();
    }

    private void OnRecoverTimer(object? s, EventArgs e)
    {
        _recoverTimer?.Stop();
        RecoverDisplay();
    }

    /// <summary>Collapses the active page's HWND while a WPF overlay (start page, settings, ...) is shown.</summary>
    private void HideWebViewWhileOverlay()
    {
        WebArea.Visibility = Visibility.Hidden;
        if (_active != null && _active.View.Visibility != Visibility.Collapsed)
            _active.View.Visibility = Visibility.Collapsed;
    }

    private void RecoverDisplay()
    {
        if (!_ready || WindowState == WindowState.Minimized) return;
        try
        {
            if (AnyOverlayOpen())
            {
                // toggle so WPF re-sends the hide to the HWND even if it believes it is already hidden
                WebArea.Visibility = Visibility.Collapsed;
                HideWebViewWhileOverlay();
                foreach (var o in Overlays)
                {
                    if (o.Visibility != Visibility.Visible) continue;
                    o.BeginAnimation(OpacityProperty, null);   // a pop-in animation cut short must not leave it faded
                    o.Opacity = 1;
                    o.InvalidateVisual();
                }
                if (DiaOverlay.Visibility == Visibility.Visible || ZenOverlay.Visibility == Visibility.Visible)
                    ApplyNewTabGradient();
                return;
            }

            // no overlay is open
            if (_active != null && string.IsNullOrEmpty(_active.Url) && !_active.Initializing && !_active.IsPrivate)
            {
                // blank tab with nothing on top of it would show the empty black surface: bring the start page back
                ShowStartPage();
                return;
            }
            WebArea.Visibility = Visibility.Visible;
            if (_active != null && _active.View.Visibility != Visibility.Visible)
                _active.View.Visibility = Visibility.Visible;
        }
        catch
        {
            // recovery is best-effort
        }
    }

    /// <summary>Theme surface colour for a WebView2 that has not painted a page yet (never black).</summary>
    private System.Drawing.Color WebViewBackColor()
    {
        var c = (TryFindResource("SurfaceBrush") as System.Windows.Media.SolidColorBrush)?.Color
                ?? System.Windows.Media.Colors.White;
        return System.Drawing.Color.FromArgb(255, c.R, c.G, c.B);
    }
}

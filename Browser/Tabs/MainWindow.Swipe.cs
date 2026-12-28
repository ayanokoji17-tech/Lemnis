using System.Windows;
using System.Windows.Input;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Lemnis;

public partial class MainWindow
{
    private const int WM_MOUSEHWHEEL = 0x020E;
    private const int HWheelThreshold = 140;

    // ---- maximize: fit the work area so the taskbar stays visible (or can still pop up when it auto-hides)
    private const int WM_GETMINMAXINFO = 0x0024;
    private const uint MONITOR_DEFAULTTONEAREST = 2;
    private const uint ABM_GETSTATE = 0x4;
    private const uint ABM_GETTASKBARPOS = 0x5;
    private const int ABS_AUTOHIDE = 0x1;
    private const int ABE_LEFT = 0, ABE_TOP = 1, ABE_RIGHT = 2, ABE_BOTTOM = 3;

    [StructLayout(LayoutKind.Sequential)] private struct NPoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public NPoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfoNative { public int Size; public NRect Monitor, Work; public int Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData { public int Size; public IntPtr Hwnd; public uint CallbackMessage; public uint Edge; public NRect Rect; public IntPtr LParam; }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfoNative info);
    [DllImport("shell32.dll")] private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    private void FitMaximizedToWorkArea(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        if (monitor == IntPtr.Zero) return;
        var mi = new MonitorInfoNative { Size = Marshal.SizeOf<MonitorInfoNative>() };
        if (!GetMonitorInfo(monitor, ref mi)) return;

        // F11 / page fullscreen: cover everything, taskbar included
        NRect r = _pageFullscreen ? mi.Monitor : mi.Work;

        if (!_pageFullscreen)
        {
            // An auto-hide taskbar is not subtracted from the work area, so the window would cover it
            // and it could never slide in. Leave 2 px on the taskbar's edge, like other maximized apps.
            var abd = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
            if (((int)(long)SHAppBarMessage(ABM_GETSTATE, ref abd) & ABS_AUTOHIDE) != 0)
            {
                var pos = new AppBarData { Size = Marshal.SizeOf<AppBarData>() };
                if (SHAppBarMessage(ABM_GETTASKBARPOS, ref pos) != UIntPtr.Zero)
                {
                    switch ((int)pos.Edge)
                    {
                        case ABE_LEFT: r.Left += 2; break;
                        case ABE_TOP: r.Top += 2; break;
                        case ABE_RIGHT: r.Right -= 2; break;
                        default: r.Bottom -= 2; break;
                    }
                }
            }
        }

        mmi.MaxPosition.X = r.Left - mi.Monitor.Left;
        mmi.MaxPosition.Y = r.Top - mi.Monitor.Top;
        mmi.MaxSize.X = r.Right - r.Left;
        mmi.MaxSize.Y = r.Bottom - r.Top;
        mmi.MaxTrackSize = mmi.MaxSize;
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    /// <summary>Tells every live page whether swipe navigation is on, and the engine's own touch swipe.</summary>
    private void ApplySwipeNavigationToAllTabs()
    {
        bool on = _settings.SwipeNavigation;
        foreach (var sp in _spaces.ToList())
            foreach (var tab in sp.Tabs.ToList())
            {
                var core = tab.View?.CoreWebView2;
                if (core == null) continue;
                _ = core.ExecuteScriptAsync("window.__qbSwipeNav=" + (on ? "true" : "false"));
            }
    }

    private int _hwheelAccum;
    private DateTime _lastHWheel = DateTime.MinValue;
    private DateTime _lastSwipe = DateTime.MinValue;
    private bool _hwheelSwipedInGesture;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource source)
            source.AddHook(WndProcHook);
        // Always start maximized. This is set HERE, after the hook above exists, so the very first maximize is fitted to the
        // work area (MainWindow.Swipe.cs). Maximizing from XAML happens before the hook and left the window shifted up/left
        // with the minimize/maximize/close buttons off-screen until it was resized.
        WindowState = WindowState.Maximized;
    }

    /// <summary>Horizontal mouse wheel / precision touchpad two-finger swipe switches Spaces.</summary>
    private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_GETMINMAXINFO)
        {
            try { FitMaximizedToWorkArea(hwnd, lParam); handled = true; } catch { }
            return IntPtr.Zero;
        }
        if (msg == WM_CLIPBOARDUPDATE) { OnClipboardUpdate(); return IntPtr.Zero; }   // MainWindow.LinkClipboard.cs
        if (msg == WM_MOUSEHWHEEL && _ready && _settings.HoldSwipeForHistory)
        {
            int delta = (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            var now = DateTime.UtcNow;

            if ((now - _lastHWheel).TotalMilliseconds > 220)
            {
                _hwheelAccum = 0;
                _hwheelSwipedInGesture = false;
            }
            _lastHWheel = now;

            if (_hwheelSwipedInGesture)
            {
                handled = true;
                return IntPtr.Zero;
            }

            _hwheelAccum += delta;

            if (Math.Abs(_hwheelAccum) >= HWheelThreshold && (now - _lastSwipe).TotalMilliseconds > 450)
            {
                int direction = _hwheelAccum > 0 ? 1 : -1;
                _hwheelSwipedInGesture = true;
                _hwheelAccum = 0;
                _lastSwipe = now;
                _ = SwitchSpaceByAsync(direction);
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    private void WireSwipe()
    {
        foreach (UIElement element in new UIElement[] { Sidebar, TitleBarBg, HorizontalTabBar, DiaOverlay })
        {
            element.IsManipulationEnabled = true;
            element.ManipulationCompleted += OnSwipeCompleted;
            element.PreviewMouseWheel += OnElementPreviewMouseWheel;
        }
    }

    private void OnElementPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!_ready || !_settings.HoldSwipeForHistory) return;
        // Shift + vertical wheel (or horizontal tilt) over sidebar/top bar/home canvas switches Spaces
        if ((Keyboard.Modifiers & ModifierKeys.Shift) == 0) return;

        var now = DateTime.UtcNow;
        if ((now - _lastSwipe).TotalMilliseconds < 380) return;
        _lastSwipe = now;
        e.Handled = true;
        _ = SwitchSpaceByAsync(e.Delta < 0 ? 1 : -1);
    }

    private void OnSwipeCompleted(object? sender, ManipulationCompletedEventArgs e)
    {
        if (!_settings.HoldSwipeForHistory) return;
        double dx = e.TotalManipulation.Translation.X;
        double dy = e.TotalManipulation.Translation.Y;
        if (Math.Abs(dx) > 75 && Math.Abs(dx) > 1.8 * Math.Abs(dy))
        {
            e.Handled = true;
            _ = SwitchSpaceByAsync(dx < 0 ? 1 : -1);
        }
    }

    private async Task SwitchSpaceByAsync(int delta)
    {
        if (_spaces.Count < 2) return;
        int idx = _current != null ? _spaces.IndexOf(_current) : 0;
        int next = ((idx + delta) % _spaces.Count + _spaces.Count) % _spaces.Count;
        if (AnyOverlayOpen() && DiaOverlay.Visibility != Visibility.Visible) CloseOverlays();
        await SwitchSpaceAsync(_spaces[next], delta >= 0 ? 1 : -1);
    }

    private async Task SwitchSpaceIndexAsync(int index)
    {
        if (index < 0 || index >= _spaces.Count) return;
        if (_spaces[index] == _current) return;
        int cur = _current != null ? _spaces.IndexOf(_current) : 0;
        if (AnyOverlayOpen() && DiaOverlay.Visibility != Visibility.Visible) CloseOverlays();
        await SwitchSpaceAsync(_spaces[index], index > cur ? 1 : -1);
    }
}

using System.Windows.Media.Imaging;
using System.IO;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

public partial class MainWindow
{
    // ---------------------------------------------------------------- overlays & toast

    private void ShowOverlay(Border overlay)
    {
        bool settingsAlreadyOpen = ReferenceEquals(overlay, SettingsOverlay) && SettingsOverlay.Visibility == Visibility.Visible;
        if (!settingsAlreadyOpen)
        {
            _backdropSeq++;
            if (ReferenceEquals(overlay, SettingsOverlay) && CanSnapshotBackdrop())
            {
                _ = ShowSettingsWithBackdropAsync(overlay);   // MainWindow.SettingsBackdrop.cs: snapshot the page first, then ShowOverlayCore
                return;
            }
            ResetSettingsBackdrop();
        }
        ShowOverlayCore(overlay);
    }

    private void ShowOverlayCore(Border overlay)
    {
        SpaceColorPopover.Visibility = Visibility.Collapsed;
        SpaceEditPopover.Visibility = Visibility.Collapsed;
        foreach (var o in Overlays) o.Visibility = o == overlay ? Visibility.Visible : Visibility.Collapsed;
        HideWebViewWhileOverlay(); // WebView2 is an HWND: it must be hidden for WPF overlays to show
        AnimatePopIn(overlay, slideY: 8, slideX: 0, ms: 160);
    }

    private static void AnimatePopIn(UIElement element, double slideY = 8, double slideX = 0, int ms = 160, double fromOpacity = 0.25)
    {
        var dur = TimeSpan.FromMilliseconds(ms);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        var opAnim = new DoubleAnimation(fromOpacity, 1.0, dur) { EasingFunction = ease };
        element.BeginAnimation(OpacityProperty, opAnim);

        if (element.RenderTransform is TranslateTransform tt)
        {
            if (Math.Abs(slideY) > 0.1)
                tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(slideY, 0, dur) { EasingFunction = ease });
            if (Math.Abs(slideX) > 0.1)
                tt.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(slideX, 0, dur) { EasingFunction = ease });
        }
    }

    private void CloseOverlays()
    {
        bool settingsWasOpen = SettingsOverlay.Visibility == Visibility.Visible;
        _backdropSeq++;   // cancels a Settings open that is still taking its snapshot
        foreach (var o in Overlays) o.Visibility = Visibility.Collapsed;
        WebArea.Visibility = Visibility.Visible;
        if (_active != null) _active.View.Visibility = Visibility.Visible;
        ClosePeekView();
        if (_settingsBackdropOn) ResetSettingsBackdrop();
        if (settingsWasOpen) NudgeWebViewRepaint();
    }

    private bool AnyOverlayOpen() => Overlays.Any(o => o.Visibility == Visibility.Visible);

    private void ShowToast(string message, Action? undoAction = null, string actionLabel = "Undo", double seconds = 4.5)
    {
        _toastTimer.Stop();
        _toastTimer.Interval = TimeSpan.FromSeconds(seconds);
        ToastText.Text = message;
        ToastUndoButton.Content = actionLabel;
        _toastUndoAction = undoAction;
        ToastUndoButton.Visibility = undoAction != null ? Visibility.Visible : Visibility.Collapsed;
        ToastPill.Visibility = Visibility.Visible;
        _toastTimer.Start();
    }
}

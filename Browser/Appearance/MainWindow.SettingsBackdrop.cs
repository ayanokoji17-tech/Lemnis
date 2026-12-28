using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Settings as a dialog over the page (0.14.119).
// Before: opening Settings painted an opaque full-window surface over the page (the page HWND has to be hidden for a WPF
// overlay to show, "airspace"), so the page vanished, and on close the hidden WebView2 could stay black until a reload.
// Now: just before the page is hidden, a snapshot of it (CapturePreviewAsync) is taken and used as the overlay's
// background, darkened a little. The page stays visible behind the small centred Settings card. Click outside the card
// (or Esc / Done / the gear) to close. After closing, the WebView2 gets a one pixel layout nudge so it repaints.
// Falls back to the old opaque background when there is nothing to snapshot (blank tab, split view, start page).
public partial class MainWindow
{
    private bool _settingsBackdropOn;
    private int _backdropSeq;

    private bool CanSnapshotBackdrop()
    {
        var tab = _active;
        if (tab == null || tab.View.CoreWebView2 == null) return false;
        string url = tab.Url ?? "";
        if (url.Length == 0 || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return false;
        if (AnyOverlayOpen()) return false;
        if (WebArea.Visibility != Visibility.Visible || tab.View.Visibility != Visibility.Visible) return false;
        if (Pane2Frame.Visibility == Visibility.Visible || Pane3Frame.Visibility == Visibility.Visible || Pane4Frame.Visibility == Visibility.Visible) return false;
        return true;
    }

    private async Task ShowSettingsWithBackdropAsync(Border overlay)
    {
        int seq = ++_backdropSeq;
        Brush? brush = null;
        try
        {
            var capture = CaptureBackdropBrushAsync();
            var done = await Task.WhenAny(capture, Task.Delay(700));
            if (done == capture) brush = await capture;
        }
        catch { brush = null; }

        if (seq != _backdropSeq) return;   // closed or replaced while the snapshot was taken

        if (brush != null)
        {
            overlay.Background = brush;
            _settingsBackdropOn = true;
        }
        else ResetSettingsBackdrop();
        ShowOverlayCore(overlay);
    }

    private async Task<Brush?> CaptureBackdropBrushAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core == null) return null;
        using var ms = new MemoryStream();
        await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
        ms.Position = 0;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();

        var rect = new Rect(0, 0, bmp.Width, bmp.Height);
        var group = new DrawingGroup();
        group.Children.Add(new ImageDrawing(bmp, rect));
        group.Children.Add(new GeometryDrawing(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)), null, new RectangleGeometry(rect)));
        group.Freeze();
        var brush = new DrawingBrush(group) { Stretch = Stretch.Fill };
        brush.Freeze();
        return brush;
    }

    private void ResetSettingsBackdrop()
    {
        _settingsBackdropOn = false;
        SettingsOverlay.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
    }

    /// <summary>A WebView2 that was hidden can come back black. A 1 px layout change forces it to repaint.</summary>
    private void NudgeWebViewRepaint()
    {
        var tab = _active;
        if (tab == null) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                if (_active != tab || AnyOverlayOpen()) return;
                var v = tab.View;
                var old = v.Margin;
                v.Margin = new Thickness(old.Left, old.Top, old.Right + 1, old.Bottom);
                v.UpdateLayout();
                v.Margin = old;
                v.UpdateLayout();
                RecoverDisplay();
            }
            catch { }
        }), DispatcherPriority.Background);
    }
}

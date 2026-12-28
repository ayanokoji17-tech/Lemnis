using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Screenshots (0.14.43): >shot = visible part of the page, >regionshot = drag a rectangle over a frozen copy of the
// page. Both go to the clipboard; the toast's "Save" writes a PNG to Pictures\Lemnis Captures.
// Also in the page menu. (The older >screenshot still saves the visible area straight to a file.)
public partial class MainWindow
{
    private async Task<BitmapSource?> CaptureVisibleBitmapAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) { ShowToast("Open a page first"); return null; }
        try
        {
            using var ms = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, ms);
            ms.Position = 0;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { ShowToast("Screenshot failed"); return null; }
    }

    private void DeliverShot(BitmapSource bmp)
    {
        try { Clipboard.SetImage(bmp); } catch { }
        if (_settings.EditShots) ShowToast("Screenshot copied", () => EditShot(bmp), "Edit", 7);   // MainWindow.ShotEditor.cs
        else ShowToast("Screenshot copied", () => SaveShot(bmp), "Save", 6);
    }

    private void SaveShot(BitmapSource bmp)
    {
        try
        {
            string folder = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Lemnis Captures");
            Directory.CreateDirectory(folder);
            string file = System.IO.Path.Combine(folder, $"shot_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using (var fs = File.Create(file)) enc.Save(fs);
            ShowToast("Saved to Pictures\\Lemnis Captures");
        }
        catch { ShowToast("Could not save the screenshot"); }
    }

    private async Task ShotVisibleAsync()
    {
        var bmp = await CaptureVisibleBitmapAsync();
        if (bmp != null) DeliverShot(bmp);
    }

    private async Task ShotRegionAsync()
    {
        var view = _active?.View;
        var bmp = await CaptureVisibleBitmapAsync();
        if (bmp is null || view is null || view.ActualWidth < 10 || view.ActualHeight < 10) return;

        // A borderless window exactly over the page shows the frozen capture (a separate window, so no airspace issue).
        var dpi = VisualTreeHelper.GetDpi(this);
        Point tl = view.PointToScreen(new Point(0, 0));
        double w = view.ActualWidth, h = view.ActualHeight;
        var canvas = new Canvas { Width = w, Height = h, Background = new ImageBrush(bmp) { Stretch = Stretch.Fill }, Cursor = Cursors.Cross };
        var shade = new Rectangle { Width = w, Height = h, Fill = new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), IsHitTestVisible = false };
        var sel = new Rectangle { Stroke = Brushes.White, StrokeThickness = 1.5, StrokeDashArray = new DoubleCollection { 4, 3 },
            Fill = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var hint = new TextBlock { Text = "Drag to select an area · Esc cancels", Foreground = Brushes.White, FontSize = 13,
            Background = new SolidColorBrush(Color.FromArgb(160, 0, 0, 0)), Padding = new Thickness(10, 5, 10, 5), IsHitTestVisible = false };
        Canvas.SetLeft(hint, 12); Canvas.SetTop(hint, 12);
        canvas.Children.Add(shade);
        canvas.Children.Add(sel);
        canvas.Children.Add(hint);
        var win = new Window
        {
            Owner = this, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            AllowsTransparency = false, Content = canvas, SizeToContent = SizeToContent.Manual,
            Left = tl.X / dpi.DpiScaleX, Top = tl.Y / dpi.DpiScaleY, Width = w, Height = h,
            WindowStartupLocation = WindowStartupLocation.Manual, Topmost = true,
        };
        Point start = default;
        bool dragging = false;
        Rect chosen = Rect.Empty;
        canvas.MouseLeftButtonDown += (_, e) =>
        {
            start = e.GetPosition(canvas);
            dragging = true;
            canvas.CaptureMouse();
            sel.Visibility = Visibility.Visible;
            Canvas.SetLeft(sel, start.X); Canvas.SetTop(sel, start.Y); sel.Width = 0; sel.Height = 0;
        };
        canvas.MouseMove += (_, e) =>
        {
            if (!dragging) return;
            var r = new Rect(start, e.GetPosition(canvas));
            Canvas.SetLeft(sel, r.X); Canvas.SetTop(sel, r.Y); sel.Width = r.Width; sel.Height = r.Height;
        };
        canvas.MouseLeftButtonUp += (_, e) =>
        {
            if (!dragging) return;
            dragging = false;
            canvas.ReleaseMouseCapture();
            chosen = new Rect(start, e.GetPosition(canvas));
            chosen.Intersect(new Rect(0, 0, w, h));
            win.Close();
        };
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        win.ShowDialog();

        if (chosen.IsEmpty || chosen.Width < 4 || chosen.Height < 4) return;
        // Capture pixels vs. window DIPs: scale by the bitmap's real size so any DPI works.
        double sx = bmp.PixelWidth / w, sy = bmp.PixelHeight / h;
        var px = new Int32Rect((int)(chosen.X * sx), (int)(chosen.Y * sy),
            Math.Max(1, (int)(chosen.Width * sx)), Math.Max(1, (int)(chosen.Height * sy)));
        px.Width = Math.Min(px.Width, bmp.PixelWidth - px.X);
        px.Height = Math.Min(px.Height, bmp.PixelHeight - px.Y);
        if (px.Width <= 0 || px.Height <= 0) return;
        var crop = new CroppedBitmap(bmp, px);
        crop.Freeze();
        DeliverShot(crop);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Lemnis;

// Screenshot editor (0.14.105, queue 7 item 82). After >shot / >regionshot / the page-menu screenshots the toast offers "Edit" (when
// Settings > Tabs > "Edit screenshots after capture" is on, default on; otherwise it keeps offering "Save"). The editor window has:
// Pen, Highlighter, Eraser (ink strokes), Pixelate (drag a box: hides text/faces), Crop (drag a box), colour + thickness, Undo
// (undoes the last stroke or the last pixelate/crop), Copy, Save (PNG in Pictures\Lemnis Captures) and Close. Pixelate and Crop
// first flatten the ink into the picture. Pure WPF (InkCanvas), no engine call. UNVERIFIED on Windows.
public partial class MainWindow
{
    private void EditShot(BitmapSource original)
    {
        var (bg, fg, card, subtle) = DialogColors();
        var undo = new Stack<BitmapSource>();
        BitmapSource baseBmp = original;
        double pw = baseBmp.PixelWidth, ph = baseBmp.PixelHeight;

        var image = new System.Windows.Controls.Image { Source = baseBmp, Width = pw, Height = ph, Stretch = Stretch.Fill };
        var ink = new InkCanvas { Width = pw, Height = ph, Background = Brushes.Transparent, EditingMode = InkCanvasEditingMode.Ink };
        ink.DefaultDrawingAttributes = new DrawingAttributes { Color = Colors.Red, Width = 4, Height = 4, FitToCurve = true };
        var overlay = new Canvas { Width = pw, Height = ph, Background = Brushes.Transparent, Visibility = Visibility.Collapsed, Cursor = Cursors.Cross };
        var box = new Rectangle { Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 3 }, Fill = new SolidColorBrush(Color.FromArgb(40, 0, 120, 255)), Visibility = Visibility.Collapsed };
        overlay.Children.Add(box);
        var stage = new Grid { Width = pw, Height = ph };
        stage.Children.Add(image); stage.Children.Add(ink); stage.Children.Add(overlay);
        var view = new Viewbox { Stretch = Stretch.Uniform, Child = stage, Margin = new Thickness(8) };

        string mode = "pen";
        var win = new Window
        {
            Title = "Edit screenshot", Owner = this, Width = Math.Min(1100, SystemParameters.WorkArea.Width - 80), Height = Math.Min(760, SystemParameters.WorkArea.Height - 80),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = bg, ShowInTaskbar = false,
        };

        BitmapSource Flatten()
        {
            var rtb = new RenderTargetBitmap((int)pw, (int)ph, 96, 96, PixelFormats.Pbgra32);
            stage.Measure(new Size(pw, ph)); stage.Arrange(new Rect(0, 0, pw, ph));
            overlay.Visibility = Visibility.Collapsed;
            rtb.Render(stage);
            rtb.Freeze();
            return rtb;
        }
        void SetBase(BitmapSource b)
        {
            baseBmp = b; pw = b.PixelWidth; ph = b.PixelHeight;
            image.Source = b; image.Width = pw; image.Height = ph;
            ink.Strokes.Clear(); ink.Width = pw; ink.Height = ph;
            overlay.Width = pw; overlay.Height = ph; stage.Width = pw; stage.Height = ph;
        }
        void SetMode(string m)
        {
            mode = m;
            bool region = m == "pixelate" || m == "crop";
            overlay.Visibility = region ? Visibility.Visible : Visibility.Collapsed;
            box.Visibility = Visibility.Collapsed;
            ink.IsHitTestVisible = !region;
            if (m == "erase") ink.EditingMode = InkCanvasEditingMode.EraseByStroke;
            else { ink.EditingMode = InkCanvasEditingMode.Ink; ink.DefaultDrawingAttributes.IsHighlighter = m == "highlight"; }
        }

        Point p0 = default; bool drag = false;
        overlay.MouseLeftButtonDown += (_, e) => { p0 = e.GetPosition(overlay); drag = true; overlay.CaptureMouse(); box.Visibility = Visibility.Visible; Canvas.SetLeft(box, p0.X); Canvas.SetTop(box, p0.Y); box.Width = 0; box.Height = 0; };
        overlay.MouseMove += (_, e) => { if (!drag) return; var r = new Rect(p0, e.GetPosition(overlay)); Canvas.SetLeft(box, r.X); Canvas.SetTop(box, r.Y); box.Width = r.Width; box.Height = r.Height; };
        overlay.MouseLeftButtonUp += (_, e) =>
        {
            if (!drag) return;
            drag = false; overlay.ReleaseMouseCapture();
            var r = new Rect(p0, e.GetPosition(overlay));
            r.Intersect(new Rect(0, 0, pw, ph));
            box.Visibility = Visibility.Collapsed;
            if (r.IsEmpty || r.Width < 6 || r.Height < 6) return;
            var flat = Flatten();
            undo.Push(baseBmp);
            var ir = new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
            if (mode == "crop") SetBase(new CroppedBitmap(flat, ir));
            else
            {
                // pixelate: shrink the area to blocks of ~10 px and draw it back without smoothing
                var part = new CroppedBitmap(flat, ir);
                double f = Math.Max(1.0 / 10, 1.0 / Math.Max(1, Math.Min(ir.Width, ir.Height) / 2));
                var small = new TransformedBitmap(part, new ScaleTransform(f, f));
                var dv = new DrawingVisual();
                RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.NearestNeighbor);
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawImage(flat, new Rect(0, 0, pw, ph));
                    dc.DrawImage(small, new Rect(ir.X, ir.Y, ir.Width, ir.Height));
                }
                var rtb = new RenderTargetBitmap((int)pw, (int)ph, 96, 96, PixelFormats.Pbgra32);
                rtb.Render(dv); rtb.Freeze();
                SetBase(rtb);
            }
        };

        Button Tool(string text, string m)
        {
            var b = MakeDialogButton(text); b.Margin = new Thickness(0, 0, 4, 0);
            b.Click += (_, _) => SetMode(m);
            return b;
        }
        var colors = new ComboBox { Width = 82, Margin = new Thickness(8, 0, 4, 0), ItemsSource = new[] { "Red", "Yellow", "Blue", "Green", "Black", "White" }, SelectedIndex = 0 };
        colors.SelectionChanged += (_, _) =>
        {
            ink.DefaultDrawingAttributes.Color = (colors.SelectedItem as string) switch
            { "Yellow" => Colors.Gold, "Blue" => Colors.DodgerBlue, "Green" => Colors.LimeGreen, "Black" => Colors.Black, "White" => Colors.White, _ => Colors.Red };
        };
        var sizes = new ComboBox { Width = 58, Margin = new Thickness(0, 0, 8, 0), ItemsSource = new[] { "Thin", "Medium", "Thick" }, SelectedIndex = 1 };
        sizes.SelectionChanged += (_, _) =>
        {
            double w = sizes.SelectedIndex == 0 ? 2 : sizes.SelectedIndex == 2 ? 10 : 4;
            ink.DefaultDrawingAttributes.Width = w; ink.DefaultDrawingAttributes.Height = w;
        };
        var undoBtn = MakeDialogButton("Undo"); undoBtn.Margin = new Thickness(0, 0, 8, 0);
        undoBtn.Click += (_, _) =>
        {
            if (ink.Strokes.Count > 0) ink.Strokes.RemoveAt(ink.Strokes.Count - 1);
            else if (undo.Count > 0) SetBase(undo.Pop());
        };
        var copy = MakeDialogButton("Copy"); copy.Margin = new Thickness(0, 0, 4, 0);
        copy.Click += (_, _) => { try { Clipboard.SetImage(Flatten()); ShowToast("Edited screenshot copied", seconds: 2.5); } catch { } };
        var save = MakeDialogButton("Save"); save.Margin = new Thickness(0, 0, 4, 0);
        save.Click += (_, _) => SaveShot(Flatten());
        var close = MakeDialogButton("Close"); close.IsCancel = true;
        close.Click += (_, _) => win.Close();

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 8, 8, 0) };
        foreach (var el in new UIElement[] { Tool("Pen", "pen"), Tool("Highlighter", "highlight"), Tool("Eraser", "erase"), Tool("Pixelate", "pixelate"), Tool("Crop", "crop"), colors, sizes, undoBtn, copy, save, close })
            bar.Children.Add(el);
        var dock = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top);
        dock.Children.Add(bar);
        dock.Children.Add(view);
        win.Content = dock;
        win.Show();
    }
}

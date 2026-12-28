using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using QRCoder;

namespace Lemnis;

// QR code of the current page (0.14.36): page menu "QR code for this page…" and >qr. Built locally with QRCoder
// (nothing is sent to a website), shown in a small dialog; scan it with a phone to open the page there.
public partial class MainWindow
{
    private void ShowQrDialog()
    {
        string url = _active?.Url ?? "";
        if (string.IsNullOrWhiteSpace(url)) { ShowToast("Open a page first"); return; }

        BitmapImage img;
        try
        {
            using var gen = new QRCodeGenerator();
            using var data = gen.CreateQrCode(url, QRCodeGenerator.ECCLevel.M);
            byte[] png = new PngByteQRCode(data).GetGraphic(8);
            img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(png);
            img.EndInit();
            img.Freeze();
        }
        catch
        {
            ShowToast("This address is too long for a QR code");
            return;
        }

        var (bg, fg, _, subtle) = DialogColors();
        var pic = new Image { Source = img, Width = 260, Height = 260, Stretch = System.Windows.Media.Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
        System.Windows.Media.RenderOptions.SetBitmapScalingMode(pic, System.Windows.Media.BitmapScalingMode.NearestNeighbor);
        var frame = new Border { Background = System.Windows.Media.Brushes.White, Padding = new Thickness(10), Child = pic,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
        var label = new TextBlock { Text = url, Foreground = subtle, TextWrapping = TextWrapping.Wrap, MaxHeight = 60,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 10) };
        var copy = MakeDialogButton("Copy link");
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(frame);
        panel.Children.Add(label);
        panel.Children.Add(copy);
        var win = new Window { Title = "QR code", Owner = this, Content = panel, Background = bg, Width = 340,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        copy.Click += (_, _) => { try { Clipboard.SetText(url); ShowToast("Link copied"); } catch { } };
        win.ShowDialog();
    }
}

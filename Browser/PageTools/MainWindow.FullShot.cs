using System.IO;
using System.Text.Json;
using System.Windows.Media.Imaging;

namespace Lemnis;

// Full-page screenshot (0.14.60): >screenshot, >capture, >fullshot, >fullpage and page menu "Screenshot of the whole page".
// Uses the DevTools protocol: Page.getLayoutMetrics gives the document size, Page.captureScreenshot with
// captureBeyondViewport draws all of it without scrolling. Height is capped at 16000 px (Chromium texture limit); the
// toast says so when a page was cut. The image is copied to the clipboard and the toast offers Save (same as the
// visible-area shot in MainWindow.Shots.cs). Falls back to the visible-area capture if the protocol call fails.
public partial class MainWindow
{
    private const int FullShotMaxHeight = 16000;

    private async Task ShotFullPageAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) { ShowToast("Open a page first"); return; }
        try
        {
            ShowToast("Capturing the whole page…", null, "Undo", 20);
            using var metrics = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}"));
            var root = metrics.RootElement;
            var size = root.TryGetProperty("cssContentSize", out var cs) ? cs : root.GetProperty("contentSize");
            double w = Math.Max(1, Math.Ceiling(size.GetProperty("width").GetDouble()));
            double h = Math.Max(1, Math.Ceiling(size.GetProperty("height").GetDouble()));
            bool cut = h > FullShotMaxHeight;
            if (cut) h = FullShotMaxHeight;
            if (w > 8000) w = 8000;
            string args = "{\"format\":\"png\",\"fromSurface\":true,\"captureBeyondViewport\":true,\"clip\":{\"x\":0,\"y\":0,\"width\":" +
                w.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"height\":" + h.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"scale\":1}}";
            using var shot = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", args));
            byte[] png = Convert.FromBase64String(shot.RootElement.GetProperty("data").GetString() ?? "");
            using var ms = new MemoryStream(png);
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            DeliverShot(img);
            if (cut) ShowToast("Whole page copied (cut at 16000 px)", () => SaveShot(img), "Save", 7);
        }
        catch
        {
            ShowToast("Whole-page capture failed, using the visible area");
            await ShotVisibleAsync();
        }
    }
}

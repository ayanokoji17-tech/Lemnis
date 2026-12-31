using System.Windows;

namespace Lemnis;

// Blank tabs, new Spaces, and Home actions show the built-in Lemnis start page.
public partial class MainWindow
{
    private static bool IsStartPageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        return url.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase);
    }

    private void ShowStartPage()
    {
        if (string.Equals(_settings.NewTabMode, "Zen bar", StringComparison.OrdinalIgnoreCase))
        {
            ZenBox.Text = "";
            ShowOverlay(ZenOverlay);
            FocusLater(ZenBox);
        }
        else
        {
            DiaBox.Text = "";
            ShowOverlay(DiaOverlay);
            FocusLater(DiaBox);
        }
    }
}

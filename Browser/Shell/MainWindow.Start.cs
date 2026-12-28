using System.Windows;

namespace Lemnis;

// Start page handling: new tabs / new Spaces / app launch show the Lemnis
// search page (the Dia / Zen bar overlay) instead of loading a website.
public partial class MainWindow
{
    private static bool IsStartPageUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return true;
        if (url.StartsWith("about:blank", StringComparison.OrdinalIgnoreCase)) return true;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u)
            && u.Host.EndsWith("ecosia.org", StringComparison.OrdinalIgnoreCase)
            && (u.AbsolutePath.Length == 0 || u.AbsolutePath == "/")
            && string.IsNullOrEmpty(u.Query))
            return true;
        return false;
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

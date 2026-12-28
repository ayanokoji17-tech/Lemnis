using System.Windows;

namespace Lemnis;

// Translate this page (0.14.32): the globe button next to the reading-mode button, the page menu item and ">translate"
// open the current page through Google Translate in a NEW tab (the original tab stays untouched).
// The target language is the Windows display language (TranslateActiveAsync(lang) accepts another code).
public partial class MainWindow
{
    private async Task TranslateActiveAsync(string? lang = null)
    {
        string url = _active?.Url ?? "";
        if (!(url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
        {
            ShowToast("Only web pages can be translated");
            return;
        }
        string tl = (lang ?? "").Trim().ToLowerInvariant();
        if (tl.Length == 0)
        {
            try { tl = System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName; } catch { tl = "en"; }
        }
        if (tl.Length < 2 || tl.Length > 8 || tl == "iv") tl = "en";
        string target = "https://translate.google.com/translate?sl=auto&tl=" + Uri.EscapeDataString(tl)
                      + "&u=" + Uri.EscapeDataString(url);
        await AddTabAsync(target, _current?.Name, true, _active?.IsPrivate ?? false);
    }
}

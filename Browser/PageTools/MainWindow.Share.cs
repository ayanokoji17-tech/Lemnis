using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Share page (0.14.78, queue 5 item 53). Page menu "Share page…" and >share open a small menu at the pointer: Email link
// (opens the default mail app with the title and address filled in), Copy link, Copy title and link, QR code.
// The Windows share sheet (DataTransferManager) needs a WinRT target framework, so it is not used (see PROJECT_CONTEXT.md).
public partial class MainWindow
{
    private void ShareActive()
    {
        var tab = _active;
        string url = tab?.Url ?? "";
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) { ShowToast("Open a web page to share it"); return; }
        string title = string.IsNullOrWhiteSpace(tab!.Title) ? url : tab.Title;
        var menu = new ContextMenu { Placement = System.Windows.Controls.Primitives.PlacementMode.Mouse };
        MenuItem Add(string header, Action act)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
            return mi;
        }
        Add("Email link", () =>
        {
            try
            {
                string mailto = "mailto:?subject=" + Uri.EscapeDataString(title) + "&body=" + Uri.EscapeDataString(url);
                Process.Start(new ProcessStartInfo(mailto) { UseShellExecute = true });
            }
            catch { ShowToast("No mail app is set up in Windows"); }
        });
        Add("Copy link", () => CopyShare(url, "Link copied"));
        Add("Copy title and link", () => CopyShare(title + "\n" + url, "Title and link copied"));
        Add("QR code…", ShowQrDialog);
        menu.IsOpen = true;
    }

    private void CopyShare(string text, string toast)
    {
        try { Clipboard.SetText(text); ShowToast(toast); }
        catch { ShowToast("Could not copy"); }
    }
}

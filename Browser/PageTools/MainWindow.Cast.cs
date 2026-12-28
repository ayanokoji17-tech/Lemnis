using System.Diagnostics;
using System.Windows;

namespace Lemnis;

// Cast / play to a TV or speaker (0.14.34): the WebView2 version used here (1.0.2957.106) has no Cast API, so the menu item
// and ">cast" open the Windows "Connect" panel (same as Win+K), where you pick a wireless display or speaker. Audio of any
// tab can then be sent there; to mirror the whole window choose "Extend/Duplicate" in that panel.
public partial class MainWindow
{
    private void OpenCastPanel()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings-connectabledevices:devicediscovery") { UseShellExecute = true });
            ShowToast("Pick your TV or speaker in the Windows Connect panel");
        }
        catch
        {
            ShowToast("Press Win+K to open Windows' Connect panel (cast to a TV or speaker)");
        }
    }
}

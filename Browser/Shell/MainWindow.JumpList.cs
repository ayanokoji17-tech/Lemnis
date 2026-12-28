using System.IO;
using System.Windows.Shell;

namespace Lemnis;

// Taskbar jump list (0.14.81, queue 5 item 56). Right-click the Lemnis taskbar icon: "New window" and "New private
// tab". Each entry starts the program with --new-window / --new-private; ExternalLaunch.ExtractUrls turns them into the
// internal commands qbcmd:newwindow / qbcmd:private, which a running window receives through the same pipe as links
// (MainWindow.External.cs). Built once at startup; skipped for guests, profiles other than the default and bench mode
// (the entries would start the wrong profile). UNVERIFIED on Windows. Under `dotnet run` the program is dotnet.exe, so the
// jump list only works from the built .exe.
public partial class MainWindow
{
    private void BuildJumpList()
    {
        try
        {
            if (RunFlags.Bench || RunFlags.IsGuest || !string.IsNullOrEmpty(RunFlags.ProfileName)) return;
            string exe = Environment.ProcessPath ?? "";
            if (exe.Length == 0 || string.Equals(Path.GetFileNameWithoutExtension(exe), "dotnet", StringComparison.OrdinalIgnoreCase)) return;
            var list = new JumpList { ShowFrequentCategory = false, ShowRecentCategory = false };
            list.JumpItems.Add(new JumpTask { Title = "New window", ApplicationPath = exe, Arguments = "--new-window", IconResourcePath = exe, Description = "Open a new Lemnis window" });
            list.JumpItems.Add(new JumpTask { Title = "New private tab", ApplicationPath = exe, Arguments = "--new-private", IconResourcePath = exe, Description = "Open a private tab" });
            JumpList.SetJumpList(System.Windows.Application.Current, list);
        }
        catch { /* jump lists are optional */ }
    }

    /// <summary>Runs an internal qbcmd: command from the jump list. True when it was one.</summary>
    private bool TryRunLaunchCommand(string url)
    {
        switch (url)
        {
            case "qbcmd:newwindow": OpenNewWindow(); return true;
            case "qbcmd:private": HandleShortcut("n", true); return true;
            case "qbcmd:kiosk": EnterKiosk(); return true;   // MainWindow.Kiosk.cs
            default: return false;
        }
    }
}

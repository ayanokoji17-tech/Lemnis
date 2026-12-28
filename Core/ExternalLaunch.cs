using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using Microsoft.Win32;

namespace Lemnis;

// What a "main browser" needs from Windows:
//  1. One running window. A second launch (for example a link clicked in another app) hands its URLs to the
//     running instance through a per-user named pipe and exits.
//  2. Command-line / file arguments are turned into safe URLs (http, https, or local html/pdf files only).
//  3. Registration as a web browser (HKCU only, no admin rights) so Lemnis shows up in
//     Settings > Default apps. Windows does not let apps set themselves as default; the user confirms there.
public static class ExternalLaunch
{
    private const string MutexName = @"Local\Lemnis.SingleInstance";
    private const string Header = "QB1";
    private static Mutex? _mutex;
    private static CancellationTokenSource? _cts;

    private static string PipeName
    {
        get
        {
            var sb = new StringBuilder("Lemnis.Pipe.");
            foreach (char c in Environment.UserName) sb.Append(char.IsLetterOrDigit(c) ? c : '_');
            if (RunFlags.ProfileName.Length > 0) { sb.Append('.'); foreach (char c in RunFlags.ProfileName) sb.Append(char.IsLetterOrDigit(c) ? c : '_'); }   // one pipe per profile (0.14.59)
            return sb.ToString();
        }
    }

    /// <summary>True if this process should run the UI. False if another instance took over the URLs.</summary>
    public static bool TryBecomePrimary(string[] urls)
    {
        try
        {
            _mutex = new Mutex(true, MutexName + (RunFlags.ProfileName.Length == 0 ? "" : "." + RunFlags.ProfileName.Replace(' ', '_')), out bool created);
            if (created) return true;
        }
        catch { return true; }

        // Another instance owns the mutex: hand over the URLs. If it cannot be reached (hung or stale), start normally.
        return !SendToRunning(urls);
    }

    private static bool SendToRunning(string[] urls)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(4000);   // the running window may still be starting; wait instead of opening a second one
            using var writer = new StreamWriter(client, new UTF8Encoding(false));
            writer.WriteLine(Header);
            foreach (var u in urls) writer.WriteLine(u);
            writer.Flush();
            return true;
        }
        catch { return false; }
    }

    /// <summary>Listens for URLs from later launches. <paramref name="onUrls"/> runs on a background thread.</summary>
    public static void StartServer(Action<string[]> onUrls)
    {
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                        PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await server.WaitForConnectionAsync(token);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    string? first = await reader.ReadLineAsync();
                    if (first != Header) continue;   // not one of ours: ignore

                    var list = new List<string>();
                    string? line;
                    while (list.Count < 20 && (line = await reader.ReadLineAsync()) != null)
                    {
                        if (line.Length > 8192) continue;
                        var n = Normalize(line);
                        if (n != null) list.Add(n);
                    }
                    onUrls(list.ToArray());
                }
                catch (OperationCanceledException) { break; }
                catch { try { await Task.Delay(500, token); } catch { break; } }
            }
        }, token);
    }

    public static void Stop()
    {
        try { _cts?.Cancel(); } catch { }
        try { _mutex?.ReleaseMutex(); } catch { }
    }

    // ---------------------------------------------------------------- argument handling

    private static readonly string[] FileExtensions = { ".htm", ".html", ".xhtml", ".pdf", ".svg" };

    public static string[] ExtractUrls(IEnumerable<string> args)
    {
        var result = new List<string>();
        foreach (var a in args)
        {
            if (a.StartsWith("--app=", StringComparison.OrdinalIgnoreCase))   // 0.14.54: installed-site shortcut
            {
                var appUrl = Normalize(a.Substring(6));
                if (appUrl != null && (appUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || appUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                    result.Add("qbapp:" + appUrl);
                continue;
            }
            if (a == "--new-window") { result.Add("qbcmd:newwindow"); continue; }   // 0.14.81 jump list
            if (a == "--new-private") { result.Add("qbcmd:private"); continue; }
            if (a == "--kiosk") { result.Add("qbcmd:kiosk"); continue; }   // 0.14.97
            if (string.IsNullOrWhiteSpace(a) || a.StartsWith('-')) continue;   // other flags are ignored
            var n = Normalize(a);
            if (n != null) result.Add(n);
        }
        return result.ToArray();
    }

    /// <summary>Only web pages and local html/pdf files may be opened from outside. javascript:, data: etc. are rejected.</summary>
    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string s = raw.Trim().Trim('"');
        if (s.Length == 0) return null;
        // internal commands (0.14.81) and installed-site launches must survive the pipe to a running window
        if (s == "qbcmd:newwindow" || s == "qbcmd:private" || s == "qbcmd:kiosk") return s;
        if (s.StartsWith("qbapp:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(s.Substring(6), UriKind.Absolute, out var appUri)
            && (appUri.Scheme == Uri.UriSchemeHttp || appUri.Scheme == Uri.UriSchemeHttps)) return "qbapp:" + appUri.AbsoluteUri;

        if (Uri.TryCreate(s, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) return uri.AbsoluteUri;
            if (uri.Scheme == Uri.UriSchemeFile && uri.IsFile)
                return IsAllowedFile(uri.LocalPath) ? uri.AbsoluteUri : null;
        }

        try
        {
            string full = Path.GetFullPath(s);
            if (IsAllowedFile(full)) return new Uri(full).AbsoluteUri;
        }
        catch { }

        // bare host such as "example.com/page"
        if (!s.Contains(' ') && s.Contains('.') && !s.Contains(':') &&
            Uri.TryCreate("https://" + s, UriKind.Absolute, out var guess))
            return guess.AbsoluteUri;
        return null;
    }

    private static bool IsAllowedFile(string path)
    {
        try
        {
            return File.Exists(path) &&
                   FileExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}

// ---------------------------------------------------------------- default browser registration
public static class DefaultBrowser
{
    private const string AppName = "Lemnis";
    private const string ClientKey = @"Software\Clients\StartMenuInternet\Lemnis";
    private const string UrlProgId = "LemnisURL";
    private const string HtmlProgId = "LemnisHTML";

    private static string ExePath => Environment.ProcessPath ?? "";

    public static bool IsRegistered()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications");
            return k?.GetValue(AppName) is string;
        }
        catch { return false; }
    }

    /// <summary>True when Windows currently sends both http and https links to Lemnis.</summary>
    public static bool IsDefault()
    {
        try
        {
            using var httpsKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice");
            using var httpKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice");
            bool httpsOk = string.Equals(httpsKey?.GetValue("ProgId") as string, UrlProgId, StringComparison.OrdinalIgnoreCase);
            bool httpOk = string.Equals(httpKey?.GetValue("ProgId") as string, UrlProgId, StringComparison.OrdinalIgnoreCase);
            return httpsOk && httpOk;
        }
        catch { return false; }
    }

    /// <summary>Registers Lemnis if missing (HKCU only, no admin), or updates paths if the exe was moved.</summary>
    public static void RefreshIfStale()
    {
        try
        {
            if (ExePath.Length == 0 || RunFlags.Bench || RunFlags.IsGuest) return;
            if (!IsRegistered()) { Register(); return; }
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + UrlProgId + @"\shell\open\command");
            string? cmd = k?.GetValue("") as string;
            if (cmd == null || !cmd.Contains(ExePath, StringComparison.OrdinalIgnoreCase)) Register();
        }
        catch { }
    }

    public static bool Register()
    {
        string exe = ExePath;
        if (exe.Length == 0) return false;
        try
        {
            string command = $"\"{exe}\" \"%1\"";
            string icon = $"\"{exe}\",0";

            WriteProgId(UrlProgId, "Lemnis URL", command, icon, isUrl: true);
            WriteProgId(HtmlProgId, "Lemnis HTML Document", command, icon, isUrl: false);

            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey))
                k.SetValue("", AppName);
            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey + @"\DefaultIcon"))
                k.SetValue("", icon);
            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey + @"\shell\open\command"))
                k.SetValue("", $"\"{exe}\"");

            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey + @"\Capabilities"))
            {
                k.SetValue("ApplicationName", AppName);
                k.SetValue("ApplicationDescription", "A fast, light browser with spaces, pins and a low memory footprint.");
                k.SetValue("ApplicationIcon", icon);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey + @"\Capabilities\URLAssociations"))
            {
                k.SetValue("http", UrlProgId);
                k.SetValue("https", UrlProgId);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey + @"\Capabilities\FileAssociations"))
            {
                foreach (var ext in new[] { ".htm", ".html", ".xhtml", ".pdf", ".svg" })
                    k.SetValue(ext, HtmlProgId);
            }
            using (var k = Registry.CurrentUser.CreateSubKey(ClientKey + @"\Capabilities\StartMenu"))
                k.SetValue("StartMenuInternet", "Lemnis");

            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
                k.SetValue(AppName, ClientKey + @"\Capabilities");

            // "Open with" list for http/https links and html / pdf / svg files, and the per-exe entry Windows looks up
            foreach (var scheme in new[] { "http", "https" })
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + scheme + @"\OpenWithProgids"))
                    k.SetValue(UrlProgId, Array.Empty<byte>(), RegistryValueKind.None);
            foreach (var ext in new[] { ".htm", ".html", ".xhtml", ".pdf", ".svg" })
                using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids"))
                    k.SetValue(HtmlProgId, Array.Empty<byte>(), RegistryValueKind.None);
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + Path.GetFileName(exe)))
                k.SetValue("FriendlyAppName", AppName);
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\" + Path.GetFileName(exe) + @"\shell\open\command"))
                k.SetValue("", command);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Removes everything Register() wrote. Used by the uninstaller (--unregister-default).</summary>
    public static void Unregister()
    {
        try
        {
            string exeName = Path.GetFileName(ExePath);
            Registry.CurrentUser.DeleteSubKeyTree(ClientKey, false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + UrlProgId, false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + HtmlProgId, false);
            if (exeName.Length > 0) Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\" + exeName, false);
            using (var k = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
                k?.DeleteValue(AppName, false);
            foreach (var scheme in new[] { "http", "https" })
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + scheme + @"\OpenWithProgids", true))
                    k?.DeleteValue(UrlProgId, false);
            foreach (var ext in new[] { ".htm", ".html", ".xhtml", ".pdf", ".svg" })
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids", true))
                    k?.DeleteValue(HtmlProgId, false);
        }
        catch { }
    }

    private static void WriteProgId(string progId, string friendly, string command, string icon, bool isUrl)
    {
        using var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + progId);
        root.SetValue("", friendly);
        root.SetValue("FriendlyTypeName", friendly);
        if (isUrl) root.SetValue("URL Protocol", "");
        using (var k = root.CreateSubKey("DefaultIcon")) k.SetValue("", icon);
        using (var k = root.CreateSubKey(@"shell\open\command")) k.SetValue("", command);
    }

    /// <summary>Opens Windows Settings on the page where the person picks the default browser.</summary>
    public static void OpenWindowsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(AppName))
            { UseShellExecute = true });
        }
        catch
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); } catch { }
        }
    }
}

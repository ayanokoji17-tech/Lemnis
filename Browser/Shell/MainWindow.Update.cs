using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace Lemnis;

// Self-update: check the configured feed on launch, verify the zip's SHA-256 and (when configured) the publisher's RSA signature,
// then stage it and swap the files in when the app next closes.
// Nothing restarts on its own. A custom UpdateFeedUrl overrides the built-in feed.
//
// Feed JSON (served over HTTPS):  { "version": "0.13.0", "url": "https://.../Lemnis-0.13.0.zip",
//                                   "sha256": "<hex of the zip>", "signature": "<base64 RSA-SHA256 over the sha256 hex text>" }
// Sign with:  RSA.SignData(Encoding.UTF8.GetBytes(sha256Hex), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
public partial class MainWindow
{
    /// <summary>RSA public key in XML format (RSA.ToXmlString(false)). Paste yours here; empty = updates are never installed.</summary>
    private const string UpdatePublicKeyXml = "";

    /// <summary>
    /// GitHub repo that hosts the releases, as "owner/name". It must be public. Used as a fallback if the GitHub Pages
    /// update manifest (UpdateLinkUrl) cannot be reached.
    /// </summary>
    private const string UpdateGitHubRepo = "ayanokoji17-tech/Lemnis";
    /// <summary>
    /// Default latest.json hosted on the Lemnis GitHub Pages site. A non-empty UpdateFeedUrl overrides it.
    /// </summary>
    private const string UpdateLinkUrl = "https://ayanokoji17-tech.github.io/Lemnis/latest.json";
    private string UpdateFeedAddress => string.IsNullOrWhiteSpace(_settings.UpdateFeedUrl)
        ? UpdateLinkUrl
        : _settings.UpdateFeedUrl.Trim();

    private static bool GitHubUpdatesConfigured =>
        UpdateGitHubRepo.Contains('/') && !UpdateGitHubRepo.StartsWith("YOUR-", StringComparison.Ordinal);

    private static string UpdateRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lemnis", "Update");
    private static string StagedDir => Path.Combine(UpdateRoot, "staged");
    private static readonly HttpClient UpdateHttp = new() { Timeout = TimeSpan.FromSeconds(120) };

    private async void StartUpdateCheck()
    {
        try
        {
            if (!_settings.AutoUpdate) return;
            if (UpdateFeedAddress.Length == 0 && !GitHubUpdatesConfigured) return;
            await Task.Delay(TimeSpan.FromSeconds(10));   // every launch, after the window is up
            await CheckForUpdateAsync(quiet: true);
        }
        catch { /* best effort */ }
    }

    private async Task CheckForUpdateAsync(bool quiet)
    {
        FileStream checkLock;
        try
        {
            Directory.CreateDirectory(UpdateRoot);
            checkLock = new FileStream(
                Path.Combine(UpdateRoot, "check.lock"),
                FileMode.OpenOrCreate,
                FileAccess.ReadWrite,
                FileShare.None);
        }
        catch (IOException ex) when ((ex.HResult & 0xFFFF) is 32 or 33)
        {
            if (!quiet) ShowToast("An update check is already in progress.");
            return;
        }
        catch (Exception ex)
        {
            if (!quiet) ShowToast("Update check failed: " + Trunc(ex.Message, 80));
            return;
        }

        using (checkLock)
        {
            // A manual check must consult GitHub directly; an older but reachable Pages manifest
            // otherwise counts as success and silently prevents the GitHub release fallback.
            if (!quiet && string.IsNullOrWhiteSpace(_settings.UpdateFeedUrl) && GitHubUpdatesConfigured)
            {
                await CheckGitHubUpdateAsync(quiet: false);
                return;
            }

            if (UpdateFeedAddress.Length > 0)
            {
                bool ok = await CheckFeedUpdateAsync(quiet);
                if (ok) return;
            }
            if (GitHubUpdatesConfigured)
            {
                await CheckGitHubUpdateAsync(quiet);
                return;
            }
            if (UpdateFeedAddress.Length > 0 && !quiet)
                await CheckFeedUpdateAsync(quiet: false);
        }
    }

    /// <summary>
    /// Looks at the latest GitHub release of UpdateGitHubRepo. A release counts when its tag (v0.14.125) is newer than this build and it has a
    /// .zip asset with Lemnis.exe at its root. The zip is checked against the SHA-256 GitHub records for the asset (or a .sha256 file next to it).
    /// If UpdatePublicKeyXml is set, a .sig file next to the zip (base64 RSA signature over the hash text) is required as well.
    /// </summary>
    private async Task CheckGitHubUpdateAsync(bool quiet)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{UpdateGitHubRepo}/releases/latest");
            req.Headers.UserAgent.ParseAdd("Lemnis-updater");
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var resp = await UpdateHttp.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                if (!quiet) ShowToast(resp.StatusCode == System.Net.HttpStatusCode.NotFound
                    ? "No published release found on GitHub yet (the repo must be public)."
                    : $"Update check failed (GitHub answered {(int)resp.StatusCode}).");
                return;
            }
            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True) return;

            string ver = (root.GetProperty("tag_name").GetString() ?? "").Trim().TrimStart('v', 'V');
            var current = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0);
            if (!Version.TryParse(ver, out var latest) || latest <= current)
            {
                if (!quiet) ShowToast("No updates available. You're up to date, my friend.");
                return;
            }
            string staged = Path.Combine(StagedDir, ".version");
            if (File.Exists(staged) && File.ReadAllText(staged).Trim() == ver)
            {
                if (!quiet) ShowToast($"Version {ver} is ready; it installs when you close Lemnis.");
                return;
            }

            // pick the update zip (not the Setup installer), plus the hash / signature files that sit next to it
            JsonElement? zipAsset = null;
            var assets = root.GetProperty("assets").EnumerateArray().ToList();
            foreach (var a in assets)
            {
                string n = a.GetProperty("name").GetString() ?? "";
                if (!n.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || n.Contains("setup", StringComparison.OrdinalIgnoreCase)) continue;
                if (zipAsset is null || n.StartsWith("Lemnis", StringComparison.OrdinalIgnoreCase)) zipAsset = a;
            }
            if (zipAsset is null) { if (!quiet) ShowToast($"Release {ver} has no update .zip attached."); return; }
            string zipName = zipAsset.Value.GetProperty("name").GetString() ?? "";
            string url = zipAsset.Value.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return;

            string? FindAssetUrl(string name) => assets
                .Where(a => string.Equals(a.GetProperty("name").GetString(), name, StringComparison.OrdinalIgnoreCase))
                .Select(a => a.GetProperty("browser_download_url").GetString()).FirstOrDefault();
            static string FirstToken(string text) => text.Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim().ToLowerInvariant() ?? "";

            string sha = "";
            if (zipAsset.Value.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String)
            {
                string d = dg.GetString() ?? "";
                if (d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) sha = d[7..].Trim().ToLowerInvariant();
            }
            if (sha.Length == 0)
            {
                string? shaUrl = FindAssetUrl(zipName + ".sha256");
                if (shaUrl != null && shaUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                    sha = FirstToken(await UpdateHttp.GetStringAsync(shaUrl));
            }
            if (sha.Length != 64) { if (!quiet) ShowToast("Release has no SHA-256 checksum; ignored."); return; }

            if (UpdatePublicKeyXml.Length > 0)
            {
                string? sigUrl = FindAssetUrl(zipName + ".sig");
                if (sigUrl is null || !sigUrl.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                { if (!quiet) ShowToast("Release is not signed; ignored."); return; }
                string sig = (await UpdateHttp.GetStringAsync(sigUrl)).Trim();
                using var rsa = RSA.Create();
                rsa.FromXmlString(UpdatePublicKeyXml);
                if (!rsa.VerifyData(Encoding.UTF8.GetBytes(sha), Convert.FromBase64String(sig), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                { if (!quiet) ShowToast("Update signature is not valid; ignored."); return; }
            }

            if (!quiet) ShowToast($"Lemnis {ver} update available. Downloading now.", seconds: 8);
            await StageVerifiedZipAsync(ver, url, sha, quiet);
        }
        catch (Exception ex)
        {
            if (!quiet) ShowToast("Update check failed: " + Trunc(ex.Message, 80));
        }
    }

    /// <summary>Downloads the zip, checks it against the expected SHA-256, unpacks it into the staging folder (installed when the app closes).</summary>
    private async Task StageVerifiedZipAsync(string ver, string url, string sha, bool quiet)
    {
        Directory.CreateDirectory(UpdateRoot);
        string zipPath = Path.Combine(UpdateRoot, "pending.zip");
        await using (var net = await UpdateHttp.GetStreamAsync(url))
        await using (var file = File.Create(zipPath))
            await net.CopyToAsync(file);

        string actual;
        await using (var fs = File.OpenRead(zipPath))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
        if (actual != sha) { File.Delete(zipPath); if (!quiet) ShowToast("Update download failed its checksum; ignored."); return; }

        if (Directory.Exists(StagedDir)) Directory.Delete(StagedDir, true);
        Directory.CreateDirectory(StagedDir);
        string full = Path.GetFullPath(StagedDir) + Path.DirectorySeparatorChar;
        using (var zip = ZipFile.OpenRead(zipPath))
        {
            if (!zip.Entries.Any(e => string.Equals(e.FullName, "Lemnis.exe", StringComparison.OrdinalIgnoreCase)))
            { zip.Dispose(); File.Delete(zipPath); if (!quiet) ShowToast("Update zip has no Lemnis.exe at its root; ignored."); return; }
            foreach (var entry in zip.Entries)
            {
                string dest = Path.GetFullPath(Path.Combine(StagedDir, entry.FullName));
                if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("bad path");
                if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(dest); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                entry.ExtractToFile(dest, true);
            }
        }
        File.Delete(zipPath);
        File.WriteAllText(Path.Combine(StagedDir, ".version"), ver);
        ShowToast($"Lemnis {ver} downloaded. It installs when you close the app.", seconds: 8);
    }

    /// <summary>A number 0-99 chosen once per install and remembered, used to decide whether this install is inside a staged rollout.</summary>
    private static int UpdateBucket()
    {
        try
        {
            string f = Path.Combine(UpdateRoot, "bucket.txt");
            if (File.Exists(f) && int.TryParse(File.ReadAllText(f).Trim(), out var b) && b is >= 0 and < 100) return b;
            Directory.CreateDirectory(UpdateRoot);
            int nb = RandomNumberGenerator.GetInt32(100);
            File.WriteAllText(f, nb.ToString());
            return nb;
        }
        catch { return 0; }
    }

    private async Task<bool> CheckFeedUpdateAsync(bool quiet)
    {
        try
        {
            var feedUrl = UpdateFeedAddress;
            if (!feedUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) { if (!quiet) ShowToast("Update feed must be an https:// address."); return false; }

            using var doc = JsonDocument.Parse(await UpdateHttp.GetStringAsync(feedUrl));
            var root = doc.RootElement;
            string ver = root.GetProperty("version").GetString() ?? "";
            string url = root.GetProperty("url").GetString() ?? "";
            string sha = (root.GetProperty("sha256").GetString() ?? "").ToLowerInvariant();
            string sig = root.TryGetProperty("signature", out var sg) ? sg.GetString() ?? "" : "";
            if (sha.Length != 64) { if (!quiet) ShowToast("Update file has no valid sha256; ignored."); return false; }

            var current = typeof(MainWindow).Assembly.GetName().Version ?? new Version(0, 0);
            if (!Version.TryParse(ver, out var latest) || latest <= current)
            {
                if (!quiet) ShowToast("No updates available. You're up to date, my friend.");
                // The Pages manifest can lag behind GitHub (or point at an older build). For the built-in
                // feed, fall through to the GitHub releases check so a published release still installs.
                return !string.IsNullOrWhiteSpace(_settings.UpdateFeedUrl);
            }
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return false;
            // staged rollout: "rollout": 10 in latest.json means only ~10% of installs take it yet; 0 pauses it. "Check now" always takes it.
            int rollout = root.TryGetProperty("rollout", out var ro) && ro.TryGetInt32(out var rv) ? Math.Clamp(rv, 0, 100) : 100;
            if (quiet && UpdateBucket() >= rollout) return true;
            if (File.Exists(Path.Combine(StagedDir, ".version")) && File.ReadAllText(Path.Combine(StagedDir, ".version")).Trim() == ver)
            {
                if (!quiet) ShowToast($"Version {ver} is ready; it installs when you close Lemnis.");
                return true;
            }

            // With a signing key built in, the signature over the hash text must check out. Without one, the https address
            // plus the SHA-256 in the update file is the protection (anyone who can edit your site could push an update).
            if (UpdatePublicKeyXml.Length > 0)
            {
                using var rsa = RSA.Create();
                rsa.FromXmlString(UpdatePublicKeyXml);
                if (sig.Length == 0 || !rsa.VerifyData(Encoding.UTF8.GetBytes(sha), Convert.FromBase64String(sig),
                        HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                { if (!quiet) ShowToast("Update signature is not valid; ignored."); return true; }
            }

            Directory.CreateDirectory(UpdateRoot);
            string zipPath = Path.Combine(UpdateRoot, "pending.zip");
            await using (var net = await UpdateHttp.GetStreamAsync(url))
            await using (var file = File.Create(zipPath))
                await net.CopyToAsync(file);

            string actual;
            await using (var fs = File.OpenRead(zipPath))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(fs)).ToLowerInvariant();
            if (actual != sha) { File.Delete(zipPath); if (!quiet) ShowToast("Update download failed its checksum; ignored."); return true; }

            if (Directory.Exists(StagedDir)) Directory.Delete(StagedDir, true);
            Directory.CreateDirectory(StagedDir);
            string full = Path.GetFullPath(StagedDir) + Path.DirectorySeparatorChar;
            using (var zip = ZipFile.OpenRead(zipPath))
            {
                foreach (var entry in zip.Entries)
                {
                    string dest = Path.GetFullPath(Path.Combine(StagedDir, entry.FullName));
                    if (!dest.StartsWith(full, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("bad path");
                    if (string.IsNullOrEmpty(entry.Name)) { Directory.CreateDirectory(dest); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                }
            }
            File.Delete(zipPath);
            File.WriteAllText(Path.Combine(StagedDir, ".version"), ver);
            ShowToast($"Lemnis {ver} downloaded. It installs when you close the app.", seconds: 8);
            return true;
        }
        catch (Exception ex)
        {
            if (!quiet) ShowToast("Update check failed: " + Trunc(ex.Message, 80));
            return false;
        }
    }

    /// <summary>On exit: if a verified build is staged, start a hidden script that waits for us to quit, copies it over the app folder and removes the stage.</summary>
    private void ApplyStagedUpdateOnExit()
    {
        try
        {
            if (!Directory.Exists(StagedDir) || !File.Exists(Path.Combine(StagedDir, ".version"))) return;
            string appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            int pid = Environment.ProcessId;
            string script = Path.Combine(UpdateRoot, "apply.cmd");
            File.WriteAllText(script,
                "@echo off\r\n" +
                $":wait\r\ntasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul\r\nif not errorlevel 1 (timeout /t 1 >nul & goto wait)\r\n" +
                $"del \"{StagedDir}\\.version\"\r\n" +
                $"copy /Y \"{appDir}\\Lemnis.exe\" \"{appDir}\\Lemnis.previous.exe\" >nul\r\n" +   // keep the old build so you can roll back
                $"xcopy \"{StagedDir}\\*\" \"{appDir}\\\" /E /Y /I /Q >nul\r\n" +
                $"rmdir /S /Q \"{StagedDir}\"\r\n");
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"") { CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden });
        }
        catch { /* best effort */ }
    }
}

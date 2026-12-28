using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Lemnis;

/// <summary>One installed extension, persisted in %LOCALAPPDATA%\Lemnis\extensions.json.</summary>
public class ExtensionRecord
{
    /// <summary>Store / CRX id: 32 letters a-p.</summary>
    public string Id { get; set; } = "";
    /// <summary>Id WebView2 reports after AddBrowserExtensionAsync. Normally equal to Id because the CRX public key is kept as "key" in manifest.json.</summary>
    public string RuntimeId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Version { get; set; } = "";
    public string Description { get; set; } = "";
    /// <summary>Unpacked folder WebView2 loads: Extensions\{id}\{version}. Never modified after it is created.</summary>
    public string Folder { get; set; } = "";
    public string PopupPage { get; set; } = "";
    public string OptionsPage { get; set; } = "";
    /// <summary>Base64 SubjectPublicKeyInfo written to manifest.json "key" (keeps the id stable).</summary>
    public string Key { get; set; } = "";
    /// <summary>chrome | edge | crx | unpacked</summary>
    public string Source { get; set; } = "chrome";
    /// <summary>For crx/unpacked: where it was installed from.</summary>
    public string OriginPath { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public DateTime InstalledAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public string EffectiveId => string.IsNullOrEmpty(RuntimeId) ? Id : RuntimeId;
}

/// <summary>
/// Installs Chrome extensions without Chrome:
///   1. downloads the CRX3 package from the Chrome Web Store (or Edge Add-ons) update endpoint,
///   2. verifies every signature in the CRX3 header and that the package id matches its own key,
///   3. unpacks it, removes "_metadata", writes the public key into manifest.json as "key",
///   4. records it in extensions.json. MainWindow.Extensions.cs then registers the folder with
///      every WebView2 profile via CoreWebView2Profile.AddBrowserExtensionAsync.
/// </summary>
public static class ExtensionStore
{
    /// <summary>Chrome version reported to the store. Too old and the store refuses MV3-only packages.</summary>
    public const string ChromeVersion = "131.0.0.0";

    private const int FieldRsa = 2;              // CrxFileHeader.sha256_with_rsa
    private const int FieldEcdsa = 3;            // CrxFileHeader.sha256_with_ecdsa
    private const int FieldSignedHeader = 10000; // CrxFileHeader.signed_header_data
    private static readonly byte[] Crx3Context = Encoding.ASCII.GetBytes("CRX3 SignedData\0");
    private static readonly Regex IdRegex = new(@"(?<![a-z0-9])[a-p]{32}(?![a-z0-9])", RegexOptions.Compiled);
    private static readonly JsonDocumentOptions LenientJson = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
    private static readonly object Gate = new();
    private static readonly HttpClient Http = CreateHttp();

    public static string RootDir => Path.Combine(BrowserSettings.DataDir, "Extensions");
    private static string RegistryPath => Path.Combine(BrowserSettings.DataDir, "extensions.json");

    public sealed record CrxPackage(string Id, string PublicKey, byte[] Zip);

    private static HttpClient CreateHttp()
    {
        var handler = new HttpClientHandler { AllowAutoRedirect = true, AutomaticDecompression = DecompressionMethods.All };
        var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(90) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{ChromeVersion} Safari/537.36");
        return c;
    }

    // ------------------------------------------------------------------ registry

    public static List<ExtensionRecord> Load()
    {
        lock (Gate)
        {
            try
            {
                if (File.Exists(RegistryPath))
                    return JsonSerializer.Deserialize<List<ExtensionRecord>>(File.ReadAllText(RegistryPath)) ?? new();
            }
            catch
            {
                // corrupt file: start empty (folders are pruned, profiles resynced)
            }
            return new();
        }
    }

    public static void Save(List<ExtensionRecord> list)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(BrowserSettings.DataDir);
            string tmp = RegistryPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(list, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, RegistryPath, true);
        }
    }

    private static void Mutate(Action<List<ExtensionRecord>> change)
    {
        lock (Gate)
        {
            var list = Load();
            change(list);
            Save(list);
        }
    }

    public static void SetEnabled(string id, bool enabled) =>
        Mutate(l => { foreach (var r in l.Where(x => x.Id == id)) r.Enabled = enabled; });

    public static void SetRuntimeId(string id, string runtimeId) =>
        Mutate(l => { foreach (var r in l.Where(x => x.Id == id)) r.RuntimeId = runtimeId; });

    public static void Remove(string id)
    {
        Mutate(l => l.RemoveAll(r => r.Id == id));
        TryDelete(Path.Combine(RootDir, id)); // may fail while WebView2 holds files; PruneOrphans retries at next start
    }

    /// <summary>Deletes folders no longer referenced by extensions.json (old versions, removed extensions, failed installs).</summary>
    public static void PruneOrphans()
    {
        try
        {
            if (!Directory.Exists(RootDir)) return;
            var list = Load();
            foreach (string dir in Directory.GetDirectories(RootDir))
            {
                var rec = list.FirstOrDefault(r => r.Id == Path.GetFileName(dir));
                if (rec == null) { TryDelete(dir); continue; }
                string keep = Path.GetFullPath(rec.Folder).TrimEnd('\\', '/');
                foreach (string ver in Directory.GetDirectories(dir))
                    if (!string.Equals(Path.GetFullPath(ver).TrimEnd('\\', '/'), keep, StringComparison.OrdinalIgnoreCase))
                        TryDelete(ver);
            }
        }
        catch
        {
            // best effort
        }
    }

    // ------------------------------------------------------------------ ids & urls

    /// <summary>Finds an extension id in a store link or raw text (last 32-letter a-p run).</summary>
    public static string? ParseId(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var ms = IdRegex.Matches(text.Trim().ToLowerInvariant());
        return ms.Count > 0 ? ms[^1].Value : null;
    }

    /// <summary>Returns (id, "chrome"|"edge") when the url is an extension detail page in a store.</summary>
    public static (string Id, string Store)? StoreRefFromUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        string host = u.Host.ToLowerInvariant();
        string path = u.AbsolutePath;
        string? store = null;
        if (host == "chromewebstore.google.com" && path.StartsWith("/detail/", StringComparison.OrdinalIgnoreCase)) store = "chrome";
        else if (host == "chrome.google.com" && path.StartsWith("/webstore/detail/", StringComparison.OrdinalIgnoreCase)) store = "chrome";
        else if (host == "microsoftedge.microsoft.com" && path.StartsWith("/addons/detail/", StringComparison.OrdinalIgnoreCase)) store = "edge";
        if (store == null) return null;
        string? id = ParseId(path);
        return id == null ? null : (id, store);
    }

    public static string IdFromPublicKey(byte[] spki) => IdFromHash(SHA256.HashData(spki).AsSpan(0, 16).ToArray());

    private static string IdFromHash(byte[] hash16)
    {
        var sb = new StringBuilder(32);
        foreach (byte b in hash16)
        {
            sb.Append((char)('a' + (b >> 4)));
            sb.Append((char)('a' + (b & 0xF)));
        }
        return sb.ToString();
    }

    /// <summary>uBlock Origin Lite (MV3) on the Chrome Web Store. Full uBlock Origin is Manifest V2 and no longer loads in Chromium.</summary>
    public const string UBlockLiteId = "ddkjiahejlhfcafbddmgiahcphecmpfh";

    /// <summary>Proton Pass (official Chrome Web Store listing by Proton AG; ID as published on proton.me/support/deploy-browser-extension).</summary>
    public const string ProtonPassId = "ghmbeldphafepmbegfdlkpapadhbakde";

    public const string BitwardenId = "nngceckbapebfimnlniiiahkandclblb";
    public const string OnePasswordId = "aeblfdkhhhdcdjpifhhbdiojplfjncoa";

    // The store only answers like a real Chrome: it wants os/arch/prod/lang as well as prodversion, and installsource=ondemand.
    private static string DownloadUrl(string id, string store) => store == "edge"
        ? $"https://edge.microsoft.com/extensionwebstorebase/v1/crx?response=redirect&os=win&arch=x64&os_arch=x86_64&nacl_arch=x86-64&prod=chromiumcrx&prodchannel=&prodversion={ChromeVersion}&lang=en-US&acceptformat=crx3&x=id%3D{id}%26installsource%3Dondemand%26uc"
        : $"https://clients2.google.com/service/update2/crx?response=redirect&os=win&arch=x64&os_arch=x86_64&nacl_arch=x86-64&prod=chromiumcrx&prodchannel=&prodversion={ChromeVersion}&lang=en-US&acceptformat=crx2,crx3&x=id%3D{id}%26installsource%3Dondemand%26uc";

    public static async Task<byte[]> DownloadAsync(string id, string store)
    {
        byte[] data = await Http.GetByteArrayAsync(DownloadUrl(id, store));
        if (data.Length < 16 || data[0] != (byte)'C' || data[1] != (byte)'r' || data[2] != (byte)'2' || data[3] != (byte)'4')
            throw new InvalidDataException("The store did not return an extension package. It may be removed, paid, or not available in your region.");
        return data;
    }

    // ------------------------------------------------------------------ CRX3

    /// <summary>Parses and verifies a CRX3 file. Every proof must verify, and one must belong to the key the id is derived from.</summary>
    public static CrxPackage ParseCrx(byte[] data, string? expectedId = null)
    {
        if (data.Length < 12 || Encoding.ASCII.GetString(data, 0, 4) != "Cr24")
            throw new InvalidDataException("Not a .crx file.");
        uint version = BitConverter.ToUInt32(data, 4);
        if (version != 3) throw new InvalidDataException($"CRX version {version} is not supported (only CRX3).");
        uint headerSize = BitConverter.ToUInt32(data, 8);
        if (headerSize > (uint)(data.Length - 12)) throw new InvalidDataException("Truncated .crx file.");

        byte[] header = data.AsSpan(12, (int)headerSize).ToArray();
        byte[] zip = data.AsSpan(12 + (int)headerSize).ToArray();

        var fields = ReadFields(header);
        byte[] signedHeader = fields.Where(x => x.Field == FieldSignedHeader).Select(x => x.Data).FirstOrDefault()
            ?? throw new InvalidDataException("CRX header has no signed data.");
        byte[] crxId = ReadFields(signedHeader).Where(x => x.Field == 1).Select(x => x.Data).FirstOrDefault()
            ?? throw new InvalidDataException("CRX header has no id.");
        if (crxId.Length != 16) throw new InvalidDataException("CRX id has the wrong length.");
        string id = IdFromHash(crxId);
        if (expectedId != null && id != expectedId)
            throw new InvalidDataException($"Package id {id} does not match the requested {expectedId}.");

        // signed payload = "CRX3 SignedData\0" + uint32le(len(signed_header_data)) + signed_header_data + zip
        byte[] payload = new byte[Crx3Context.Length + 4 + signedHeader.Length + zip.Length];
        int o = 0;
        Buffer.BlockCopy(Crx3Context, 0, payload, o, Crx3Context.Length); o += Crx3Context.Length;
        BitConverter.GetBytes((uint)signedHeader.Length).CopyTo(payload, o); o += 4;
        Buffer.BlockCopy(signedHeader, 0, payload, o, signedHeader.Length); o += signedHeader.Length;
        Buffer.BlockCopy(zip, 0, payload, o, zip.Length);

        string? ownKey = null;
        int proofs = 0;
        foreach (var fld in fields.Where(x => x.Field == FieldRsa || x.Field == FieldEcdsa))
        {
            var proof = ReadFields(fld.Data);
            byte[]? pub = proof.Where(x => x.Field == 1).Select(x => x.Data).FirstOrDefault();
            byte[]? sig = proof.Where(x => x.Field == 2).Select(x => x.Data).FirstOrDefault();
            if (pub == null || sig == null) continue;

            bool ok;
            if (fld.Field == FieldRsa)
            {
                using var rsa = RSA.Create();
                rsa.ImportSubjectPublicKeyInfo(pub, out _);
                ok = rsa.VerifyData(payload, sig, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            }
            else
            {
                using var ec = ECDsa.Create();
                ec.ImportSubjectPublicKeyInfo(pub, out _);
                ok = ec.VerifyData(payload, sig, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            }
            if (!ok) throw new CryptographicException("Extension signature check failed: the package was altered.");
            proofs++;
            if (IdFromPublicKey(pub) == id) ownKey = Convert.ToBase64String(pub);
        }
        if (proofs == 0 || ownKey == null)
            throw new CryptographicException("Extension package is not signed by its own key.");
        return new CrxPackage(id, ownKey, zip);
    }

    private static List<(int Field, byte[] Data)> ReadFields(byte[] buf)
    {
        var list = new List<(int, byte[])>();
        int pos = 0;
        while (pos < buf.Length)
        {
            ulong tag = ReadVarint(buf, ref pos);
            int field = (int)(tag >> 3);
            switch ((int)(tag & 7))
            {
                case 0: ReadVarint(buf, ref pos); break;
                case 1: pos += 8; break;
                case 5: pos += 4; break;
                case 2:
                    ulong len = ReadVarint(buf, ref pos);
                    if (len > (ulong)(buf.Length - pos)) throw new InvalidDataException("Bad CRX header.");
                    list.Add((field, buf.AsSpan(pos, (int)len).ToArray()));
                    pos += (int)len;
                    break;
                default: throw new InvalidDataException("Bad CRX header.");
            }
        }
        return list;
    }

    private static ulong ReadVarint(byte[] b, ref int pos)
    {
        ulong result = 0;
        int shift = 0;
        while (true)
        {
            if (pos >= b.Length || shift > 63) throw new InvalidDataException("Bad CRX header.");
            byte x = b[pos++];
            result |= (ulong)(x & 0x7F) << shift;
            if ((x & 0x80) == 0) return result;
            shift += 7;
        }
    }

    // ------------------------------------------------------------------ install

    public static async Task<ExtensionRecord> InstallFromStoreAsync(string id, string store = "chrome")
    {
        byte[] data = await DownloadAsync(id, store);
        return await Task.Run(() =>
        {
            var pkg = ParseCrx(data, id);
            return Install(pkg.Id, pkg.PublicKey, store, "", tmp => ExtractZip(pkg.Zip, tmp));
        });
    }

    public static async Task<ExtensionRecord> InstallFromCrxFileAsync(string path)
    {
        byte[] data = await File.ReadAllBytesAsync(path);
        return await Task.Run(() =>
        {
            var pkg = ParseCrx(data);
            return Install(pkg.Id, pkg.PublicKey, "crx", path, tmp => ExtractZip(pkg.Zip, tmp));
        });
    }

    /// <summary>Copies a developer folder (with manifest.json) into the store. Re-loading the same folder keeps its id.</summary>
    public static Task<ExtensionRecord> InstallUnpackedAsync(string folder) => Task.Run(() =>
    {
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
            throw new FileNotFoundException("That folder has no manifest.json.");
        string key = ReadManifest(folder) is { } m ? Str(Get(m, "key")) : "";
        if (key.Length == 0)
            key = Load().FirstOrDefault(r => r.Source == "unpacked"
                    && string.Equals(r.OriginPath, folder, StringComparison.OrdinalIgnoreCase))?.Key ?? "";
        if (key.Length == 0)
        {
            using var rsa = RSA.Create(2048);
            key = Convert.ToBase64String(rsa.ExportSubjectPublicKeyInfo());
        }
        string id = IdFromPublicKey(Convert.FromBase64String(key));
        return Install(id, key, "unpacked", folder, tmp => CopyDirectory(folder, tmp));
    });

    /// <summary>Downloads the store version and installs it if it is newer. Returns the new record, or null when up to date.</summary>
    public static async Task<ExtensionRecord?> UpdateIfNewerAsync(ExtensionRecord rec)
    {
        if (rec.Source is not ("chrome" or "edge")) return null;
        byte[] data = await DownloadAsync(rec.Id, rec.Source);
        return await Task.Run<ExtensionRecord?>(() =>
        {
            var pkg = ParseCrx(data, rec.Id);
            if (!IsNewer(ZipManifestVersion(pkg.Zip), rec.Version)) return null;
            return Install(pkg.Id, pkg.PublicKey, rec.Source, rec.OriginPath, tmp => ExtractZip(pkg.Zip, tmp));
        });
    }

    private static ExtensionRecord Install(string id, string key, string source, string origin, Action<string> populate)
    {
        Directory.CreateDirectory(RootDir);
        string tmp = Path.Combine(RootDir, ".tmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            populate(tmp);
            var manifest = PrepareFolder(tmp, key);
            string version = Str(Get(manifest, "version"));
            if (version.Length == 0) version = "0";
            // unpacked: new folder every load so edits are picked up (WebView2 must never see a folder change under it)
            string folderName = SafeName(source == "unpacked" ? $"{version}_{DateTime.Now:yyyyMMddHHmmss}" : version);
            string final = Path.Combine(RootDir, id, folderName);
            Directory.CreateDirectory(Path.Combine(RootDir, id));
            // Never rewrite a version folder that already exists: WebView2 drops an extension
            // from the profile if its files change after it was added.
            if (!Directory.Exists(final)) Directory.Move(tmp, final);
            else TryDelete(tmp);

            var action = Get(manifest, "action") ?? Get(manifest, "browser_action");
            string options = Str(Get(Get(manifest, "options_ui"), "page"));
            if (options.Length == 0) options = Str(Get(manifest, "options_page"));
            var rec = new ExtensionRecord
            {
                Id = id,
                RuntimeId = id,
                Key = key,
                Source = source,
                OriginPath = origin,
                Folder = final,
                Version = version,
                Name = Localize(final, manifest, Str(Get(manifest, "name"))),
                Description = Localize(final, manifest, Str(Get(manifest, "description"))),
                PopupPage = Str(Get(action, "default_popup")),
                OptionsPage = options,
            };
            if (rec.Name.Length == 0) rec.Name = id;

            Mutate(list =>
            {
                var old = list.FirstOrDefault(r => r.Id == id);
                if (old != null)
                {
                    rec.Enabled = old.Enabled;
                    rec.InstalledAt = old.InstalledAt;
                    list.Remove(old);
                }
                list.Add(rec);
            });
            return rec;
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    /// <summary>Chrome refuses unpacked extensions with root names starting with "_" (except _locales). CRX files ship "_metadata".</summary>
    private static JsonObject PrepareFolder(string folder, string key)
    {
        foreach (string d in Directory.GetDirectories(folder))
        {
            string n = Path.GetFileName(d);
            if (n.StartsWith('_') && !n.Equals("_locales", StringComparison.OrdinalIgnoreCase)) Directory.Delete(d, true);
        }
        foreach (string f in Directory.GetFiles(folder))
            if (Path.GetFileName(f).StartsWith('_')) File.Delete(f);

        var manifest = ReadManifest(folder) ?? throw new InvalidDataException("manifest.json is missing or invalid.");
        manifest.Remove("update_url");
        manifest["key"] = key;
        File.WriteAllText(Path.Combine(folder, "manifest.json"), manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        return manifest;
    }

    private static void ExtractZip(byte[] zip, string dest)
    {
        string root = Path.GetFullPath(dest).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
        using var ms = new MemoryStream(zip);
        using var za = new ZipArchive(ms, ZipArchiveMode.Read);
        foreach (var entry in za.Entries)
        {
            string full = Path.GetFullPath(Path.Combine(dest, entry.FullName));
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unsafe path in extension package.");
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(full);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            entry.ExtractToFile(full, true);
        }
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from))
            File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        foreach (string d in Directory.GetDirectories(from))
        {
            string n = Path.GetFileName(d);
            if (n is ".git" or "node_modules") continue;
            CopyDirectory(d, Path.Combine(to, n));
        }
    }

    private static string ZipManifestVersion(byte[] zip)
    {
        try
        {
            using var ms = new MemoryStream(zip);
            using var za = new ZipArchive(ms, ZipArchiveMode.Read);
            var entry = za.GetEntry("manifest.json");
            if (entry == null) return "";
            using var r = new StreamReader(entry.Open());
            return Str(Get(JsonNode.Parse(r.ReadToEnd(), null, LenientJson), "version"));
        }
        catch
        {
            return "";
        }
    }

    private static bool IsNewer(string candidate, string current)
    {
        int[] Parts(string v) => v.Split('.').Select(p => int.TryParse(p, out int n) ? n : 0).ToArray();
        int[] a = Parts(candidate), b = Parts(current);
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    // ------------------------------------------------------------------ manifest helpers

    private static JsonObject? ReadManifest(string folder)
    {
        try
        {
            string p = Path.Combine(folder, "manifest.json");
            if (!File.Exists(p)) return null;
            return JsonNode.Parse(File.ReadAllText(p), null, LenientJson) as JsonObject;
        }
        catch
        {
            return null;
        }
    }

    private static JsonNode? Get(JsonNode? node, string key) =>
        node is JsonObject o && o.TryGetPropertyValue(key, out var v) ? v : null;

    private static string Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";

    /// <summary>Resolves "__MSG_name__" strings from _locales.</summary>
    private static string Localize(string folder, JsonObject manifest, string text)
    {
        if (text.Length <= 8 || !text.StartsWith("__MSG_") || !text.EndsWith("__")) return text;
        string key = text[6..^2];
        string def = Str(Get(manifest, "default_locale"));
        foreach (string loc in new[] { def, "en", "en_US", "en_GB" }.Where(l => l.Length > 0).Distinct())
        {
            try
            {
                string p = Path.Combine(folder, "_locales", loc, "messages.json");
                if (!File.Exists(p)) continue;
                if (JsonNode.Parse(File.ReadAllText(p), null, LenientJson) is not JsonObject msgs) continue;
                foreach (var kv in msgs)
                {
                    if (!string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) continue;
                    string m = Str(Get(kv.Value, "message"));
                    if (m.Length > 0) return m;
                }
            }
            catch
            {
                // try next locale
            }
        }
        return text;
    }

    private static string SafeName(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Length == 0 ? "0" : s;
    }

    private static void TryDelete(string dir)
    {
        try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
    }
}

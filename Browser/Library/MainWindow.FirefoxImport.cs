using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace Lemnis;

// Import from Firefox (0.14.67). Bookmarks: Firefox keeps automatic backups as bookmarkbackups\bookmarks-*.jsonlz4
// (mozLz40 header + LZ4 block + JSON). Read directly, no SQLite needed; the newest backup of any Firefox profile is
// used, or the user picks a .jsonlz4 / .json backup file. Passwords are not imported.
public partial class MainWindow
{
    private void ImportFirefoxBookmarks()
    {
        string? file = NewestFirefoxBackup();
        if (file is null)
        {
            var dlg = new OpenFileDialog
            {
                Title = "Firefox bookmarks backup (bookmarks-….jsonlz4 or .json)",
                Filter = "Firefox backup (*.jsonlz4;*.json)|*.jsonlz4;*.json",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
            };
            if (dlg.ShowDialog(this) != true) return;
            file = dlg.FileName;
        }
        try
        {
            byte[] raw = File.ReadAllBytes(file);
            string json = file.EndsWith(".jsonlz4", StringComparison.OrdinalIgnoreCase)
                ? System.Text.Encoding.UTF8.GetString(DecodeMozLz4(raw)) : System.Text.Encoding.UTF8.GetString(raw);
            using var doc = JsonDocument.Parse(json);
            int added = 0;
            var seen = new HashSet<string>(_settings.Bookmarks.Select(b => b.Url));
            void Walk(JsonElement node, string folder)
            {
                string title = node.TryGetProperty("title", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() ?? "" : "";
                if (node.TryGetProperty("uri", out var u) && u.ValueKind == JsonValueKind.String)
                {
                    string url = u.GetString() ?? "";
                    if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || !seen.Add(url)) return;
                    _settings.Bookmarks.Add(new BookmarkEntry { Url = url, Title = title.Length > 0 ? title : url, Folder = folder });
                    added++;
                    return;
                }
                if (!node.TryGetProperty("children", out var kids) || kids.ValueKind != JsonValueKind.Array) return;
                string guid = node.TryGetProperty("guid", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() ?? "" : "";
                string next = guid switch
                {
                    "toolbar_____" => "",
                    "menu________" => "Firefox menu",
                    "unfiled_____" => "Other bookmarks",
                    "mobile______" => "Firefox mobile",
                    "root________" => folder,
                    _ => title.Length > 0 ? title : folder
                };
                foreach (var k in kids.EnumerateArray()) Walk(k, next);
            }
            Walk(doc.RootElement, "");
            BookmarksChanged();
            ShowToast($"Imported {added} new bookmarks from Firefox");
        }
        catch (Exception ex) { ShowToast("Firefox import failed: " + ex.Message); }
    }

    private static string? NewestFirefoxBackup()
    {
        try
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Mozilla", "Firefox", "Profiles");
            if (!Directory.Exists(root)) return null;
            return Directory.GetDirectories(root)
                .Select(d => Path.Combine(d, "bookmarkbackups"))
                .Where(Directory.Exists)
                .SelectMany(d => Directory.GetFiles(d, "bookmarks-*.jsonlz4"))
                .OrderByDescending(File.GetLastWriteTimeUtc)
                .FirstOrDefault();
        }
        catch { return null; }
    }

    /// <summary>mozLz40 = 8-byte magic, 4-byte little-endian size, then one raw LZ4 block.</summary>
    private static byte[] DecodeMozLz4(byte[] src)
    {
        if (src.Length < 12 || src[0] != (byte)'m' || src[1] != (byte)'o' || src[2] != (byte)'z' || src[3] != (byte)'L')
            throw new InvalidDataException("Not a Firefox .jsonlz4 file");
        int size = BitConverter.ToInt32(src, 8);
        if (size < 0 || size > 256 * 1024 * 1024) throw new InvalidDataException("Bad size");
        var dst = new byte[size];
        int s = 12, d = 0;
        while (s < src.Length)
        {
            int token = src[s++];
            int lit = token >> 4;
            if (lit == 15) { int b; do { b = src[s++]; lit += b; } while (b == 255); }
            if (d + lit > size || s + lit > src.Length) throw new InvalidDataException("Corrupt data");
            Buffer.BlockCopy(src, s, dst, d, lit);
            s += lit; d += lit;
            if (s >= src.Length) break;
            int offset = src[s] | (src[s + 1] << 8); s += 2;
            int len = token & 15;
            if (len == 15) { int b; do { b = src[s++]; len += b; } while (b == 255); }
            len += 4;
            if (offset == 0 || offset > d || d + len > size) throw new InvalidDataException("Corrupt data");
            for (int i = 0; i < len; i++, d++) dst[d] = dst[d - offset];
        }
        return dst;
    }
}

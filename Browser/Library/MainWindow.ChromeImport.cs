using System.IO;
using System.Text.Json;

namespace Lemnis;

// Import bookmarks from Chrome / Edge / Brave / Vivaldi (0.14.103, queue 7 item 79). Page menu "Import bookmarks from Chrome/Edge…",
// >importchrome / >importedge. Looks in %LOCALAPPDATA% for each browser's "User Data\<profile>\Bookmarks" (plain JSON, profiles
// Default and Profile N) and lists what it finds; Enter imports the chosen one (bookmark bar -> bar, other folders keep their names,
// duplicates by address are skipped). NOT imported: passwords and history.
// UNVERIFIED on Windows.
public partial class MainWindow
{
    private static readonly (string Name, string[] Path)[] ChromiumRoots =
    {
        ("Chrome", new[] { "Google", "Chrome", "User Data" }),
        ("Edge", new[] { "Microsoft", "Edge", "User Data" }),
        ("Brave", new[] { "BraveSoftware", "Brave-Browser", "User Data" }),
        ("Vivaldi", new[] { "Vivaldi", "User Data" }),
        ("Chromium", new[] { "Chromium", "User Data" }),
    };

    private void ImportChromiumBookmarks()
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var found = new List<PanelItem>();
        foreach (var (name, parts) in ChromiumRoots)
        {
            try
            {
                string root = Path.Combine(new[] { local }.Concat(parts).ToArray());
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root))
                {
                    string f = Path.Combine(dir, "Bookmarks");
                    string leaf = Path.GetFileName(dir);
                    if (!File.Exists(f) || !(leaf == "Default" || leaf.StartsWith("Profile "))) continue;
                    found.Add(new PanelItem { Title = name + " · " + leaf, Subtitle = f, Tag = f });
                }
            }
            catch { }
        }
        if (found.Count == 0)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "Bookmarks file of Chrome/Edge (the file named Bookmarks)", Filter = "Bookmarks|Bookmarks;*.json|All files|*.*" };
            if (dlg.ShowDialog(this) == true) ImportChromiumFile(dlg.FileName);
            return;
        }
        ShowListPanel("Import bookmarks", "Enter imports the highlighted profile · passwords: import them in your password manager", q => found.Where(x => WordsMatch(q, x.Title)).ToList(),
            (it, _) => { if (it.Tag is string f) ImportChromiumFile(f); });
    }

    private void ImportChromiumFile(string file)
    {
        try
        {
            string json;
            using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var sr = new StreamReader(fs)) json = sr.ReadToEnd();
            using var doc = JsonDocument.Parse(json);
            var seen = new HashSet<string>(_settings.Bookmarks.Select(b => b.Url), StringComparer.OrdinalIgnoreCase);
            int added = 0;
            void Walk(JsonElement node, string folder)
            {
                string type = node.TryGetProperty("type", out var ty) ? ty.GetString() ?? "" : "";
                string name = node.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                if (type == "url" && node.TryGetProperty("url", out var u))
                {
                    string url = u.GetString() ?? "";
                    if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || !seen.Add(url)) return;
                    _settings.Bookmarks.Add(new BookmarkEntry { Url = url, Title = name.Length > 0 ? name : url, Folder = folder });
                    added++;
                    return;
                }
                if (node.TryGetProperty("children", out var kids) && kids.ValueKind == JsonValueKind.Array)
                    foreach (var k in kids.EnumerateArray()) Walk(k, name.Length > 0 ? name : folder);
            }
            if (doc.RootElement.TryGetProperty("roots", out var roots))
            {
                if (roots.TryGetProperty("bookmark_bar", out var bar) && bar.TryGetProperty("children", out var bk))
                    foreach (var k in bk.EnumerateArray()) Walk(k, "");
                if (roots.TryGetProperty("other", out var other) && other.TryGetProperty("children", out var ok))
                    foreach (var k in ok.EnumerateArray()) Walk(k, "Other bookmarks");
                if (roots.TryGetProperty("synced", out var syn) && syn.TryGetProperty("children", out var sk))
                    foreach (var k in sk.EnumerateArray()) Walk(k, "Mobile bookmarks");
            }
            BookmarksChanged();
            ShowToast($"Imported {added} new bookmark{(added == 1 ? "" : "s")}");
        }
        catch (Exception ex) { ShowToast("Import failed: " + ex.Message); }
    }
}

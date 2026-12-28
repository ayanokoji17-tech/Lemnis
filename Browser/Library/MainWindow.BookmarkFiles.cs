using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Lemnis;

// Bookmarks to and from the standard HTML bookmarks file (0.14.20).
public partial class MainWindow
{
    private void ExportBookmarks()
    {
        var dlg = new SaveFileDialog { Title = "Export bookmarks", FileName = "bookmarks.html", Filter = "HTML files (*.html)|*.html" };
        if (dlg.ShowDialog(this) != true) return;
        var sb = new StringBuilder("<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META CHARSET=\"UTF-8\">\n<TITLE>Bookmarks</TITLE>\n<DL><p>\n");
        foreach (var group in _settings.Bookmarks.GroupBy(b => b.Folder))
        {
            if (group.Key != "") sb.Append($"<DT><H3>{WebUtility.HtmlEncode(group.Key)}</H3>\n<DL><p>\n");
            foreach (var b in group)
                sb.Append($"<DT><A HREF=\"{WebUtility.HtmlEncode(b.Url)}\">{WebUtility.HtmlEncode(b.Title)}</A>\n");
            if (group.Key != "") sb.Append("</DL><p>\n");
        }
        sb.Append("</DL><p>\n");
        try { File.WriteAllText(dlg.FileName, sb.ToString()); ShowToast($"Exported {_settings.Bookmarks.Count} bookmarks"); }
        catch (Exception ex) { ShowToast("Export failed: " + ex.Message); }
    }

    private void ImportBookmarksFile()
    {
        var dlg = new OpenFileDialog { Title = "Import bookmarks", Filter = "HTML files (*.html;*.htm)|*.html;*.htm" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            var folders = new Stack<string>();
            string? pending = null;
            int added = 0;
            var tags = Regex.Matches(File.ReadAllText(dlg.FileName),
                "<h3(?<h>[^>]*)>(?<folder>.*?)</h3>|<a\\s[^>]*?href=\"(?<url>[^\"]*)\"[^>]*>(?<title>.*?)</a>|<dl|</dl>",
                RegexOptions.IgnoreCase | RegexOptions.Singleline);
            foreach (Match m in tags)
            {
                if (m.Groups["folder"].Success)
                    pending = m.Groups["h"].Value.Contains("PERSONAL_TOOLBAR_FOLDER", StringComparison.OrdinalIgnoreCase)
                        ? "" : WebUtility.HtmlDecode(m.Groups["folder"].Value);
                else if (m.Groups["url"].Success)
                {
                    string url = WebUtility.HtmlDecode(m.Groups["url"].Value);
                    if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || _settings.Bookmarks.Any(b => b.Url == url)) continue;
                    _settings.Bookmarks.Add(new BookmarkEntry { Url = url, Title = WebUtility.HtmlDecode(m.Groups["title"].Value), Folder = folders.Count > 0 ? folders.Peek() : "" });
                    added++;
                }
                else if (m.Value.StartsWith("</")) { if (folders.Count > 0) folders.Pop(); }
                else { folders.Push(pending ?? (folders.Count > 0 ? folders.Peek() : "")); pending = null; }
            }
            BookmarksChanged();
            ShowToast($"Imported {added} new bookmarks");
        }
        catch (Exception ex) { ShowToast("Import failed: " + ex.Message); }
    }
}

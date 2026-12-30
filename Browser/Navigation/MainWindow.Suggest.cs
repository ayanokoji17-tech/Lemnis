using System.Windows.Controls;

namespace Lemnis;

// Inline completion of a visited host while typing ("git" -> "github.com"). Reads only the local lists.
public partial class MainWindow
{
    // The dropdown of suggestions was removed (0.14.131). Only inline host completion is left.
    private void WireSuggestions()
    {
        foreach (var box in new[] { AddressBox, CompactAddressBox, HorizontalAddressBox, DiaBox, ZenBox }) AttachHostCompletion(box);
    }

    private void AttachHostCompletion(TextBox box)
    {
        bool skip = false;
        int lastLen = 0;
        box.TextChanged += (_, _) =>
        {
            if (skip) return;
            string text = box.Text;
            bool grew = text.Length > lastLen;
            lastLen = text.Length;
            if (!grew || !box.IsKeyboardFocusWithin || text.StartsWith('>') || box.SelectionLength != 0 || box.CaretIndex != text.Length) return;
            string? host = CompleteHost(text);
            if (host == null) return;
            skip = true;
            box.Text = host;
            box.Select(text.Length, host.Length - text.Length);
            lastLen = host.Length;
            skip = false;
        };
    }

    private string? CompleteHost(string typed)
    {
        if (typed.Length < 1 || typed.IndexOfAny(new[] { '/', ' ', ':' }) >= 0) return null;

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Count(string? url)
        {
            string h = UrlUtil.HostOf(url);
            if (h.Length == 0) return;
            if (h.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) h = h.Substring(4);
            counts[h] = counts.TryGetValue(h, out var c) ? c + 1 : 1;
        }
        foreach (var b in _settings.Bookmarks) { Count(b.Url); Count(b.Url); }
        foreach (var p in _pins.ToList()) { Count(p.Url); Count(p.Url); }
        int start = Math.Max(0, _settings.History.Count - 1500);
        for (int i = start; i < _settings.History.Count; i++) Count(_settings.History[i].Url);

        string? best = null;
        int bestCount = 0;
        foreach (var kv in counts)
        {
            if (kv.Key.Length <= typed.Length || !kv.Key.StartsWith(typed, StringComparison.OrdinalIgnoreCase)) continue;
            if (kv.Value > bestCount || (kv.Value == bestCount && best != null && kv.Key.Length < best.Length))
            {
                best = kv.Key;
                bestCount = kv.Value;
            }
        }
        return best;
    }
}

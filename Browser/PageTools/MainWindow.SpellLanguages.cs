using System.IO;
using System.Text.Json.Nodes;

namespace Lemnis;

// Several spell-check languages (0.14.72, queue item 46). Settings > Browsing > "Spell-check languages": a comma list such as
// en-US, hi, fr. WebView2 SDK 1.0.2957.106 has no API for the dictionaries, so before the engine starts for a data folder
// the list is written into Chromium's own profile file <folder>\EBWebView\Default\Preferences ("spellcheck.dictionaries").
// Empty list = leave the file alone (the Windows language is used). Restart to apply. UNVERIFIED on Windows: the Windows
// spell checker (WinUseBrowserSpellChecker) only knows languages whose language pack is installed in Windows (Settings >
// Time & language), so install the pack for each language first. If the file is locked or unreadable the step is skipped.
public partial class MainWindow
{
    private List<string> SpellLanguageList() =>
        (_settings.SpellLanguages ?? "").Split(',', ';', ' ')
            .Select(x => x.Trim()).Where(x => LangTag.IsMatch(x)).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToList();

    private void WriteSpellLanguagesToProfile(string folder)
    {
        var langs = SpellLanguageList();
        if (langs.Count == 0 || !_settings.SpellCheck) return;
        try
        {
            string dir = Path.Combine(folder, "EBWebView", "Default");
            string file = Path.Combine(dir, "Preferences");
            JsonObject root = new();
            if (File.Exists(file))
            {
                try { root = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? new JsonObject(); }
                catch { return; }   // unreadable: do not touch the user's profile
            }
            else Directory.CreateDirectory(dir);
            if (root["spellcheck"] is not JsonObject sc) { sc = new JsonObject(); root["spellcheck"] = sc; }
            var arr = new JsonArray();
            foreach (var l in langs) arr.Add(l);
            string before = sc["dictionaries"]?.ToJsonString() ?? "";
            if (before == arr.ToJsonString()) return;
            sc["dictionaries"] = arr;
            File.WriteAllText(file, root.ToJsonString());
        }
        catch { /* engine already running on this folder, or no access */ }
    }

    partial void AddMoreSettingsRowsLater15()
    {
        AddRow("Keyboard & Mouse", "mouse", "Typing", "\uE962", "\uE962",
            "Spell-check languages", "Languages to check, e.g. en-US, hi, fr (install each language in Windows first). Empty = your Windows language. Restart to apply",
            SettingText(_settings.SpellLanguages, v => _settings.SpellLanguages = v, 200),
            extraWords: "spell check spelling languages dictionary multiple several english hindi french german");
        AddMoreSettingsRowsLater16();
    }

    partial void AddMoreSettingsRowsLater16();
}

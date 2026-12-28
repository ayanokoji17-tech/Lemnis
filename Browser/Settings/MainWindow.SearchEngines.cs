using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Search engine management (0.14.68). Settings > Browsing > "Search engines" opens a dialog (also >engines / >searchengines)
// where you add your own engines (name, @keyword, URL with {0} for the query), remove them, or make one the default.
// Typing "@keyword some words" in the address bar then searches that engine; "@keyword" alone opens its home page.
// Implementation: the @keywords are written into BrowserSettings.SiteShortcuts (the existing "prefix query" feature in
// UrlUtil.ResolveInput), so the address bar, the start page and extra windows all get them with no extra code.
public partial class MainWindow
{
    private static string? CleanEngineKeyword(string? s)
    {
        s = (s ?? "").Trim().TrimStart('@').ToLowerInvariant();
        if (s.Length == 0 || s.Length > 20 || !s.All(c => char.IsLetterOrDigit(c) || c == '-' || c == '_')) return null;
        return s;
    }

    /// <summary>A usable template: http(s), exactly the {0} placeholder and no other braces; adds ?q={0} when there is none.</summary>
    private static string? CleanEngineUrl(string? s)
    {
        s = (s ?? "").Trim();
        if (!(s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))) return null;
        if (!s.Contains("{0}")) s += (s.Contains('?') ? "&q={0}" : "?q={0}");
        string rest = s.Replace("{0}", "");
        if (rest.Contains('{') || rest.Contains('}') || s.Contains(' ')) return null;
        return Uri.TryCreate(s.Replace("{0}", "x"), UriKind.Absolute, out _) ? s : null;
    }

    private void SyncEngineShortcuts()
    {
        foreach (var k in _settings.SiteShortcuts.Keys.Where(k => k.StartsWith('@')).ToList()) _settings.SiteShortcuts.Remove(k);
        foreach (var e in _settings.SearchEngines) _settings.SiteShortcuts["@" + e.Keyword] = e.Url;
        QueueSave();
    }

    private void OpenSearchEnginesDialog()
    {
        var (bg, fg, card, subtle) = DialogColors();
        var head = new TextBlock { Text = "Search engines", Foreground = fg, FontSize = 15, FontWeight = FontWeights.SemiBold };
        var note = new TextBlock
        {
            Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8),
            Text = "Type @keyword and a search in the address bar to use that engine, e.g. @wiki cats. Use {0} where the search words go."
        };
        string Describe(SearchEngineEntry e) =>
            "@" + e.Keyword + "   " + e.Name + (string.Equals(e.Url, _settings.DefaultSearchTemplate, StringComparison.Ordinal) ? "   (default)" : "") + "\n" + e.Url;
        var list = new ListBox { Height = 150, Background = card, Foreground = fg, Margin = new Thickness(0, 0, 0, 8) };
        void Fill()
        {
            list.Items.Clear();
            foreach (var e in _settings.SearchEngines) list.Items.Add(new ListBoxItem { Content = Describe(e), Tag = e, Foreground = fg });
        }
        Fill();

        TextBox Field(string hint)
        {
            var tb = new TextBox { Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 6), ToolTip = hint };
            return tb;
        }
        TextBlock Lbl(string t) => new TextBlock { Text = t, Foreground = subtle, Margin = new Thickness(0, 0, 0, 2) };
        var nameBox = Field("Name, e.g. Wikipedia");
        var kwBox = Field("Keyword, e.g. wiki");
        var urlBox = Field("https://en.wikipedia.org/w/index.php?search={0}");
        var status = new TextBlock { Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };

        var add = MakeDialogButton("Add engine");
        var remove = MakeDialogButton("Remove selected");
        var makeDefault = MakeDialogButton("Make selected the default");
        var close = MakeDialogButton("Close");
        close.IsCancel = true;
        foreach (var b in new[] { add, remove, makeDefault }) b.Margin = new Thickness(0, 0, 0, 6);

        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (UIElement c in new UIElement[]
        {
            head, note, list, Lbl("Name"), nameBox, Lbl("Keyword (without @)"), kwBox, Lbl("Address with {0}"), urlBox, status,
            add, remove, makeDefault, close
        }) panel.Children.Add(c);
        var win = new Window
        {
            Title = "Search engines", Owner = this, Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Background = bg, Width = 440, SizeToContent = SizeToContent.Height, MaxHeight = 720, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };

        add.Click += (_, _) =>
        {
            string name = nameBox.Text.Trim();
            string? kw = CleanEngineKeyword(kwBox.Text);
            string? url = CleanEngineUrl(urlBox.Text);
            if (name.Length == 0) { status.Text = "Give the engine a name."; return; }
            if (kw is null) { status.Text = "The keyword may use letters, digits, - and _ (max 20)."; return; }
            if (url is null) { status.Text = "The address must start with https:// (or http://) and may only contain {0} as a placeholder."; return; }
            if (_settings.SearchEngines.Any(e => e.Keyword == kw)) { status.Text = "@" + kw + " is already used. Remove it first."; return; }
            if (_settings.SiteShortcuts.ContainsKey(kw) || kw == "g") { status.Text = "\"" + kw + "\" is already a plain shortcut; pick another keyword."; return; }
            _settings.SearchEngines.Add(new SearchEngineEntry { Name = name, Keyword = kw, Url = url });
            SyncEngineShortcuts();
            nameBox.Clear(); kwBox.Clear(); urlBox.Clear();
            status.Text = "Added. Try @" + kw + " in the address bar.";
            Fill();
        };
        remove.Click += (_, _) =>
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not SearchEngineEntry e) { status.Text = "Select an engine first."; return; }
            _settings.SearchEngines.Remove(e);
            SyncEngineShortcuts();
            status.Text = "Removed.";
            Fill();
        };
        makeDefault.Click += (_, _) =>
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not SearchEngineEntry e) { status.Text = "Select an engine first."; return; }
            _settings.CustomSearchUrl = e.Url;
            _settings.DefaultSearchTemplate = e.Url;
            if (DefaultSearchCombo != null)
            {
                _loadingUi = true;
                DefaultSearchCombo.SelectedItem = "Custom";
                CustomSearchUrlBox.Text = e.Url;
                _loadingUi = false;
            }
            QueueSave();
            status.Text = e.Name + " is now the default search engine.";
            Fill();
        };
        close.Click += (_, _) => win.Close();
        win.ShowDialog();
    }

    partial void AddMoreSettingsRowsLater12()
    {
        var open = MakeDialogButton("Manage…");
        open.Click += (_, _) => OpenSearchEnginesDialog();
        AddRow("Browsing", "search", "Searching", "\uE721", "\uE721",
            "Search engines and @keywords", "Add your own engines and search them with @keyword in the address bar",
            open, extraWords: "search engines keyword shortcut add custom default wikipedia youtube");
        AddMoreSettingsRowsLater13();
    }

    partial void AddMoreSettingsRowsLater13();
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Named sessions (0.14.89, queue 6 item 64). Page menu "Save session…" / "Sessions…", >savesession and >sessions.
// "Save session" stores the http(s) tabs of the current Space (private tabs skipped) under a name you type
// (BrowserSettings.Sessions: name, date, addresses; no page contents, no cookies). "Sessions" opens a searchable list:
// Enter (or Ctrl+Enter) opens every tab of the session as new tabs in the current Space, Ctrl+Delete removes it.
// Saving under an existing name replaces that session. Nothing is closed when you save.
public partial class MainWindow
{
    private string? AskSessionName(string initial)
        => AskText("Save session", "Name for this session (the open tabs of this Space):", initial);

    // General one-line text prompt (0.14.90, also used by the bookmarks manager). Returns null on Cancel or empty text.
    private string? AskText(string title, string prompt, string initial, double width = 320)
    {
        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = title,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Background = bg,
        };
        var box = new TextBox { Text = initial, Width = width, Padding = new Thickness(6, 4, 6, 4), MaxLength = 2000 };
        var ok = MakeDialogButton("OK");
        var cancel = MakeDialogButton("Cancel");
        ok.IsDefault = true;
        cancel.IsCancel = true;
        ok.MinWidth = 80; cancel.MinWidth = 80;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        string? result = null;
        ok.Click += (_, _) => { result = box.Text.Trim(); win.Close(); };
        cancel.Click += (_, _) => win.Close();
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var col = new StackPanel { Margin = new Thickness(16) };
        col.Children.Add(new TextBlock { Text = prompt, Foreground = fg, Margin = new Thickness(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap, MaxWidth = width });
        col.Children.Add(box);
        col.Children.Add(buttons);
        win.Content = col;
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        win.ShowDialog();
        return string.IsNullOrWhiteSpace(result) ? null : result;
    }

    private void SaveSession()
    {
        var urls = (_current?.Tabs ?? new System.Collections.ObjectModel.ObservableCollection<BrowserTab>())
            .Where(t => !t.IsPrivate && (t.Url ?? "").StartsWith("http", StringComparison.OrdinalIgnoreCase))
            .Select(t => t.Url!)
            .ToList();
        if (urls.Count == 0) { ShowToast("No web pages open in this Space to save"); return; }
        string? name = AskSessionName("Session " + DateTime.Now.ToString("d MMM HH:mm"));
        if (name == null) return;
        _settings.Sessions.RemoveAll(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
        _settings.Sessions.Insert(0, new SessionEntry { Name = name, SavedAt = DateTime.Now, Urls = urls });
        QueueSave();
        ShowToast($"Saved session \"{name}\" ({urls.Count} tab{(urls.Count == 1 ? "" : "s")})  ·  >sessions opens it");
    }

    private void OpenSessionsPanel()
    {
        if (_settings.Sessions.Count == 0) { ShowToast("No saved sessions  ·  page menu > Save session…"); return; }
        ShowListPanel("Sessions",
            "Enter opens all its tabs · Ctrl+Delete removes the session",
            q => _settings.Sessions
                .Where(s => WordsMatch(q, s.Name))
                .Select(s => new PanelItem
                {
                    Title = s.Name,
                    Subtitle = $"{s.Urls.Count} tab{(s.Urls.Count == 1 ? "" : "s")} · {s.SavedAt:g} · {string.Join(", ", s.Urls.Take(3).Select(u => UrlUtil.HostOf(u)))}",
                    Tag = s,
                })
                .ToList(),
            (it, _newTab) => { if (it.Tag is SessionEntry s) _ = OpenSessionAsync(s); },
            it => { if (it.Tag is SessionEntry s) { _settings.Sessions.Remove(s); QueueSave(); } });
    }

    private async Task OpenSessionAsync(SessionEntry s)
    {
        bool first = true;
        foreach (var url in s.Urls.ToList())
        {
            try { await AddTabAsync(url, null, first); } catch { }
            first = false;
        }
        ShowToast($"Opened session \"{s.Name}\"");
    }
}

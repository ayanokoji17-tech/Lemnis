using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Customisable keyboard shortcuts (0.14.55). Settings > Keyboard & Mouse > "Customise shortcuts…" lists the main
// actions; Change = press the new combination, which must be Ctrl+Shift+letter (so it never clashes with the page's own
// Ctrl+letter keys). The map is BrowserSettings.CustomShortcuts: action id (e.g. "t" = Ctrl+T, "S+n" = Ctrl+Shift+N) -> new
// combo id ("S+q" = Ctrl+Shift+Q). HandleShortcut calls RemapShortcut first: the new combo runs the action, and the
// action's old combo is freed (does nothing). In-page keys are forwarded by BootstrapScript through window.__qbKeys, which
// WireCustomShortcuts injects, so a change reaches pages in tabs opened afterwards (reload open tabs or restart).
// Not remappable: Ctrl+Tab, Ctrl+1..9, zoom keys, F-keys, Ctrl+Alt swipes.
public partial class MainWindow
{
    private static readonly (string Id, string Label, string Default)[] ShortcutActions =
    {
        ("t", "New tab", "Ctrl+T"), ("w", "Close tab", "Ctrl+W"), ("S+t", "Reopen closed tab", "Ctrl+Shift+T"),
        ("n", "New window", "Ctrl+N"), ("S+n", "New private tab", "Ctrl+Shift+N"), ("l", "Focus address bar", "Ctrl+L"),
        ("k", "Tab search", "Ctrl+K"), ("f", "Find in page", "Ctrl+F"), ("r", "Reload", "Ctrl+R"),
        ("s", "Toggle sidebar", "Ctrl+S"), ("d", "Pin / unpin tab", "Ctrl+D"), ("y", "History", "Ctrl+Y"),
        ("S+j", "Downloads", "Ctrl+Shift+J"), ("S+e", "Extensions", "Ctrl+Shift+E"), ("S+c", "Copy address", "Ctrl+Shift+C"),
        ("S+r", "Reading mode", "Ctrl+Shift+R"), ("S+h", "Hide element", "Ctrl+Shift+H"), ("S+l", "Ad blocker on / off", "Ctrl+Shift+L"),
    };

    // Ctrl+Shift+letter combos the app already uses; a custom shortcut may not take them.
    private static readonly string[] ReservedCombos = { "S+i", "S+a", "S+p", "S+b", "S+o", "S+k", "S+y", "S+v", "S+u", "S+x", "S+s", "S+d", "S+[", "S+]" };

    private bool RemapShortcut(ref string key, ref bool shift)
    {
        var map = _settings.CustomShortcuts;
        if (map.Count == 0) return true;
        string id = (shift ? "S+" : "") + key;
        foreach (var kv in map)
            if (kv.Value == id)
            {
                shift = kv.Key.StartsWith("S+");
                key = shift ? kv.Key.Substring(2) : kv.Key;
                return true;
            }
        return !map.ContainsKey(id);   // the old combo of a rebound action is free again
    }

    private bool IsCustomCombo(string id) => _settings.CustomShortcuts.Values.Contains(id);

    private void WireCustomShortcuts(CoreWebView2 core)
    {
        if (RunFlags.Bench || _settings.CustomShortcuts.Count == 0) return;
        try
        {
            var keys = new Dictionary<string, bool>();
            foreach (var v in _settings.CustomShortcuts.Values) keys[v] = true;
            // also let the page forward the old combos so they are swallowed consistently (the app then ignores them)
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync("window.__qbKeys=" + JsonSerializer.Serialize(keys) + ";");
        }
        catch { }
    }

    private string ComboLabel(string id) => id.StartsWith("S+") ? "Ctrl+Shift+" + id.Substring(2).ToUpperInvariant() : "Ctrl+" + id.ToUpperInvariant();

    private void ShowShortcutsEditor()
    {
        var (bg, fg, card, subtle) = DialogColors();
        var rows = new StackPanel { Margin = new Thickness(14) };
        rows.Children.Add(new TextBlock { Text = "Customise shortcuts", Foreground = fg, FontSize = 15, FontWeight = FontWeights.SemiBold });
        var msg = new TextBlock { Text = "Click Change, then press Ctrl+Shift+a letter.", Foreground = subtle, Margin = new Thickness(0, 2, 0, 10), TextWrapping = TextWrapping.Wrap };
        rows.Children.Add(msg);
        var win = new Window { Title = "Customise shortcuts", Owner = this, Background = bg, Width = 460, Height = 560,
            WindowStartupLocation = WindowStartupLocation.CenterOwner };
        string? waiting = null;
        var combos = new Dictionary<string, TextBlock>();
        var changeButtons = new Dictionary<string, Button>();

        void Refresh()
        {
            foreach (var a in ShortcutActions)
            {
                combos[a.Id].Text = _settings.CustomShortcuts.TryGetValue(a.Id, out var c) ? ComboLabel(c) : a.Default;
                changeButtons[a.Id].Content = waiting == a.Id ? "Press keys…" : "Change";
            }
        }

        foreach (var a in ShortcutActions)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock { Text = a.Label, Foreground = fg, VerticalAlignment = VerticalAlignment.Center };
            var combo = new TextBlock { Foreground = subtle, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), MinWidth = 110 };
            var change = MakeDialogButton("Change");
            var reset = MakeDialogButton("Reset");
            reset.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(combo, 1); Grid.SetColumn(change, 2); Grid.SetColumn(reset, 3);
            row.Children.Add(label); row.Children.Add(combo); row.Children.Add(change); row.Children.Add(reset);
            rows.Children.Add(row);
            combos[a.Id] = combo;
            changeButtons[a.Id] = change;
            string id = a.Id;
            change.Click += (_, _) => { waiting = id; msg.Text = "Press Ctrl+Shift+a letter for \"" + a.Label + "\" (Esc cancels)"; Refresh(); win.Focus(); };
            reset.Click += (_, _) => { if (_settings.CustomShortcuts.Remove(id)) QueueSave(); waiting = null; msg.Text = "Reset to " + a.Default; Refresh(); };
        }

        win.PreviewKeyDown += (_, e) =>
        {
            if (waiting is null) return;
            Key k = e.Key == Key.System ? e.SystemKey : e.Key;
            if (k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt) return;
            e.Handled = true;
            if (k == Key.Escape) { waiting = null; msg.Text = "Cancelled"; Refresh(); return; }
            var mods = Keyboard.Modifiers;
            if (mods != (ModifierKeys.Control | ModifierKeys.Shift) || k < Key.A || k > Key.Z) { msg.Text = "Use Ctrl+Shift+a letter"; return; }
            string combo = "S+" + ((char)('a' + (k - Key.A))).ToString();
            bool takenByAction = ShortcutActions.Any(x => x.Id == combo && !_settings.CustomShortcuts.ContainsKey(x.Id) && x.Id != waiting);
            bool takenByCustom = _settings.CustomShortcuts.Any(kv => kv.Value == combo && kv.Key != waiting);
            if (Array.IndexOf(ReservedCombos, combo) >= 0 || takenByAction || takenByCustom)
            { msg.Text = ComboLabel(combo) + " is already used. Try another."; return; }
            _settings.CustomShortcuts[waiting] = combo;
            QueueSave();
            msg.Text = "Saved " + ComboLabel(combo) + ". Pages already open need a reload to use it.";
            waiting = null;
            Refresh();
        };

        var scroll = new ScrollViewer { Content = rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        win.Content = scroll;
        Refresh();
        win.ShowDialog();
    }

    partial void AddMoreSettingsRowsLater6()
    {
        var open = MakeDialogButton("Customise…");
        open.Click += (_, _) => ShowShortcutsEditor();
        AddRow("Keyboard & Mouse", "shortcuts", "Shortcuts", "\uE765", "\uE765",
            "Customise shortcuts", "Change the keys for common actions (Ctrl+Shift+letter)",
            open, extraWords: "shortcuts keyboard hotkeys remap rebind keys customise customize");
        AddMoreSettingsRowsLater7();
    }

    partial void AddMoreSettingsRowsLater7();
}

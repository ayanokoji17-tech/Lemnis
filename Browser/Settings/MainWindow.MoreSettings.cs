using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Settings rows added from 0.14.44 on, built in C# (no XAML): AddMoreSettingsRows() is called once from
// BuildSearchSettings after the spell-check row. Add new rows here with SettingCheck / SettingCombo / SettingText.
public partial class MainWindow
{
    private CheckBox SettingCheck(bool value, Action<bool> set)
    {
        var cb = new CheckBox { IsChecked = value };
        cb.Click += (_, _) => { set(cb.IsChecked == true); QueueSave(); };
        return cb;
    }

    private ComboBox SettingCombo(string[] items, string value, Action<string> set)
    {
        var combo = new ComboBox { ItemsSource = items, MinWidth = 170 };
        combo.SelectedItem = items.Contains(value) ? value : items[0];
        combo.SelectionChanged += (_, _) => { if (combo.SelectedItem is string s) { set(s); QueueSave(); } };
        return combo;
    }

    private TextBox SettingText(string value, Action<string> set, double width = 260)
    {
        var tb = new TextBox { Text = value, Width = width };
        tb.LostFocus += (_, _) => { set(tb.Text.Trim()); QueueSave(); };
        return tb;
    }

    private void AddMoreSettingsRows()
    {
        // 0.14.44 Secure DNS
        AddRow("Privacy", "dns", "Secure DNS", "\uE72E", "\uE968",
            "Secure DNS provider", "Looks up site addresses over encrypted HTTPS instead of plain DNS. Restart to apply",
            SettingCombo(SecureDnsChoices, _settings.SecureDnsProvider, v => _settings.SecureDnsProvider = v),
            extraWords: "secure dns doh dns over https cloudflare google quad9 nextdns privacy");
        AddRow("Privacy", "dns", "Secure DNS", "\uE72E", "\uE968",
            "Custom secure DNS address", "Used when the provider is Custom, e.g. https://dns.nextdns.io/abc123",
            SettingText(_settings.SecureDnsCustomUrl, v => _settings.SecureDnsCustomUrl = v),
            advanced: true, extraWords: "custom doh dns template url");
        AddMoreSettingsRowsLater();
    }

    // Rows of later versions go into this method (kept separate so each version's diff stays small).
    partial void AddMoreSettingsRowsLater();   // implemented in MainWindow.PinLock.cs (which chains to ...Later2, etc.)
}

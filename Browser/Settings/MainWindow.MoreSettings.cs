using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Settings controls and row registration for the browser preferences panel.
public partial class MainWindow
{
    private CheckBox SettingCheck(Func<bool> get, Action<bool> set)
    {
        var cb = new CheckBox { IsChecked = get() };
        _settingsControlRefreshers.Add(() => cb.IsChecked = get());
        cb.Click += (_, _) => { set(cb.IsChecked == true); QueueSave(); };
        return cb;
    }

    private ComboBox SettingCombo(string[] items, Func<string> get, Action<string> set)
    {
        var combo = new ComboBox { ItemsSource = items, MinWidth = 170 };
        string value = get();
        combo.SelectedItem = items.Contains(value) ? value : items[0];
        _settingsControlRefreshers.Add(() =>
        {
            string current = get();
            combo.SelectedItem = items.Contains(current) ? current : items[0];
        });
        combo.SelectionChanged += (_, _) =>
        {
            if (!_refreshingSettingsControls && combo.SelectedItem is string s) { set(s); QueueSave(); }
        };
        return combo;
    }

    private TextBox SettingText(Func<string> get, Action<string> set, double width = 260)
    {
        var tb = new TextBox { Text = get(), Width = width };
        _settingsControlRefreshers.Add(() => tb.Text = get());
        tb.LostFocus += (_, _) => { set(tb.Text.Trim()); QueueSave(); };
        return tb;
    }

    private void AddMoreSettingsRows()
    {
        AddRow("Privacy", "dns", "Secure DNS", "\uE72E", "\uE968",
            "Secure DNS provider", "Looks up site addresses over encrypted HTTPS instead of plain DNS. Restart to apply",
            SettingCombo(SecureDnsChoices, () => _settings.SecureDnsProvider, v => _settings.SecureDnsProvider = v),
            extraWords: "secure dns doh dns over https cloudflare google quad9 nextdns privacy");
        AddRow("Privacy", "dns", "Secure DNS", "\uE72E", "\uE968",
            "Custom secure DNS address", "Used when the provider is Custom, e.g. https://dns.nextdns.io/abc123",
            SettingText(() => _settings.SecureDnsCustomUrl, v => _settings.SecureDnsCustomUrl = v),
            advanced: true, extraWords: "custom doh dns template url");
        AddRemainingSettingsRows();
    }

    private void AddRemainingSettingsRows()
    {
        AddPinLockSettingsRows();
        AddSpeedSettingsRows();
        AddPopupBlockerSettingsRows();
        AddPrivacySignalSettingsRows();
        AddAutoplaySettingsRows();
        AddShortcutSettingsRows();
        AddFontSettingsRows();
        AddLanguageSettingsRows();
        AddProxySettingsRows();
        AddProfileSettingsRows();
        AddExitClearSettingsRows();
        AddSearchEngineSettingsRows();
        AddAutofillSettingsRows();
        AddCaretSettingsRows();
        AddSpellLanguageSettingsRows();
        AddPhishingSettingsRows();
        AddForceDarkSettingsRows();
        AddGestureSettingsRows();
        AddEnergySaverSettingsRows();
        AddHomeSettingsRows();
        AddVoiceSettingsRows();
        AddFolderSyncSettingsRows();
        AddSiteBlockerSettingsRows();
        AddSmoothScrollSettingsRows();
        AddErrorPageSettingsRows();
        AddAdditionalFeatureSettingsRows();
        AddWindowsHelloSettingsRows();
        AddTrackingAndTabPreviewRows();
        AddNotificationSettingsRows();
        AddReaderAndFindSettingsRows();
        AddBackupSettingsRows();
        AddSessionGuardSettingsRows();
        AddSecuritySessionRows();
        AddTabPreviewSettingsRows();
        AddToolbarExtrasSettingsRows();
    }
}

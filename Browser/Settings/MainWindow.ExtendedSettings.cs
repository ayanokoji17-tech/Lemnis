using System.Windows.Media.Imaging;
using System.IO;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

public partial class MainWindow
{
    private void WireExtendedSettingsControls()
    {
        if (DefaultSearchCombo is null) return;
        RefreshExtendedSettingsControls();

        DefaultSearchCombo.SelectionChanged += (_, _) =>
        {
            if (_loadingUi) return;
            string choice = DefaultSearchCombo.SelectedItem as string ?? "Ecosia";
            if (choice == "Custom")
            {
                string custom = CustomSearchUrlBox.Text.Trim();
                if (!string.IsNullOrWhiteSpace(custom))
                {
                    if (!custom.Contains("{0}")) custom += (custom.Contains("?") ? "&q={0}" : "?q={0}");
                    _settings.CustomSearchUrl = custom;
                    _settings.DefaultSearchTemplate = custom;
                }
            }
            else
            {
                _settings.DefaultSearchTemplate = choice switch
                {
                    "Google" => "https://www.google.com/search?q={0}",
                    "Bing" => "https://www.bing.com/search?q={0}",
                    _ => "https://www.ecosia.org/search?q={0}"
                };
            }
            QueueSave();
        };

        CustomSearchUrlBox.TextChanged += (_, _) =>
        {
            if (_loadingUi) return;
            string custom = CustomSearchUrlBox.Text.Trim();
            _settings.CustomSearchUrl = custom;
            if (!string.IsNullOrWhiteSpace(custom) && DefaultSearchCombo.SelectedItem as string == "Custom")
            {
                if (!custom.Contains("{0}")) custom += (custom.Contains("?") ? "&q={0}" : "?q={0}");
                _settings.DefaultSearchTemplate = custom;
            }
            QueueSave();
        };

        TryHttpsFirstCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.TryHttpsFirst = TryHttpsFirstCheck.IsChecked == true;
            QueueSave();
        };

        HttpsOnlyCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.HttpsOnly = HttpsOnlyCheck.IsChecked == true;
            QueueSave();
        };

        PreventCrossSiteTrackingCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.PreventCrossSiteTracking = PreventCrossSiteTrackingCheck.IsChecked == true;
            _settings.TrackingPreventionLevel = _settings.PreventCrossSiteTracking ? "Balanced" : "Off";
            ApplyTrackingPreventionToAllCores();
            RefreshSettingsControlValues();
            QueueSave();
        };

        PopupsInSmallWindowCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.PopupsInSmallWindow = PopupsInSmallWindowCheck.IsChecked == true;
            QueueSave();
        };

        HoldSwipeForHistoryCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.HoldSwipeForHistory = HoldSwipeForHistoryCheck.IsChecked == true;
            QueueSave();
        };

        ContinueCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.ContinueWhereLeftOff = ContinueCheck.IsChecked == true;
            QueueSave();
        };

        SpellCheckCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.SpellCheck = SpellCheckCheck.IsChecked == true;
            QueueSave();
            ShowToast("Spell check changes apply after you restart the browser");
        };

        SwipeNavigationCheck.Click += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.SwipeNavigation = SwipeNavigationCheck.IsChecked == true;
            QueueSave();
            ApplySwipeNavigationToAllTabs();
        };

        IdleSleepMinutesSlider.ValueChanged += (_, _) =>
        {
            if (_loadingUi) return;
            int m = (int)Math.Round(IdleSleepMinutesSlider.Value);
            _settings.AutoSuspendMinutes = m;
            IdleSleepMinutesLabel.Text = $"Sleep inactive background tabs after {m} min";
            QueueSave();
        };
        DiscardMinutesSlider.ValueChanged += (_, _) =>
        {
            if (_loadingUi) return;
            int m = (int)Math.Round(DiscardMinutesSlider.Value);
            _settings.AutoDiscardMinutes = m;
            DiscardMinutesLabel.Text = m == 0 ? "Unloading idle tabs is off" : $"Unload idle background tabs from memory after {m} min";
            QueueSave();
        };

        SettingsExportMdButton.Click += async (_, _) => await ExportPageMarkdownAsync();
        SettingsCapturePageButton.Click += async (_, _) => await CapturePageSnapshotAsync();
    }

    private void RefreshExtendedSettingsControls()
    {
        if (DefaultSearchCombo is null) return;
        _loadingUi = true;
        DefaultSearchCombo.ItemsSource = new[] { "Ecosia", "Google", "Bing", "Custom" };
        string curTmpl = _settings.DefaultSearchTemplate ?? "";
        DefaultSearchCombo.SelectedItem =
            (!string.IsNullOrWhiteSpace(_settings.CustomSearchUrl) && curTmpl == _settings.CustomSearchUrl)
            ? "Custom"
            : curTmpl.Contains("google.com") ? "Google"
            : curTmpl.Contains("bing.com") ? "Bing"
            : "Ecosia";

        CustomSearchUrlBox.Text = _settings.CustomSearchUrl ?? "";
        TryHttpsFirstCheck.IsChecked = _settings.TryHttpsFirst;
        HttpsOnlyCheck.IsChecked = _settings.HttpsOnly;
        PreventCrossSiteTrackingCheck.IsChecked = _settings.PreventCrossSiteTracking;
        PopupsInSmallWindowCheck.IsChecked = _settings.PopupsInSmallWindow;
        HoldSwipeForHistoryCheck.IsChecked = _settings.HoldSwipeForHistory;
        SwipeNavigationCheck.IsChecked = _settings.SwipeNavigation;
        SpellCheckCheck.IsChecked = _settings.SpellCheck;
        ContinueCheck.IsChecked = _settings.ContinueWhereLeftOff;

        int sleepMin = Math.Clamp(_settings.AutoSuspendMinutes <= 0 ? 10 : _settings.AutoSuspendMinutes, 1, 60);
        IdleSleepMinutesSlider.Value = sleepMin;
        IdleSleepMinutesLabel.Text = $"Sleep inactive background tabs after {sleepMin} min";
        int discardMin = Math.Clamp(_settings.AutoDiscardMinutes, 0, 120);
        DiscardMinutesSlider.Value = discardMin;
        DiscardMinutesLabel.Text = discardMin == 0 ? "Unloading idle tabs is off" : $"Unload idle background tabs from memory after {discardMin} min";
        _loadingUi = false;
    }
}

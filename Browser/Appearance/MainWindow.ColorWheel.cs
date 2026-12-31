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
    private bool _updatingWheel;

    private void InitColorWheelAndSettings()
    {
        BuildColorWheelBitmap();
        WheelTargetCombo.ItemsSource = new[]
        {
            "Gradient Start (Primary)",
            "Gradient End (Secondary)",
            "Accent Color"
        };
        WheelTargetCombo.SelectedIndex = 1;

        NavGeneralRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavAppearanceRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavCssRadio.Checked += (_, _) => { LoadCssSection(); UpdateSettingsSectionVisibility(); };
        NavPrivacyRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavLayoutRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        NavHistoryRadio.Checked += (_, _) => UpdateSettingsSectionVisibility();
        UpdateSettingsSectionVisibility();

        DefaultHomeUrlBox.TextChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.DefaultHomeUrl = DefaultHomeUrlBox.Text.Trim();
            _settings.HomePageUrl = _settings.DefaultHomeUrl;
            QueueSave();
        };

        SettingsResetDefaultsButton.Click += (_, _) =>
        {
            var def = new BrowserSettings();
            var keep = new HashSet<string>(StringComparer.Ordinal)
            {
                "UiVersion", "SetupCompleted", "PasswordManagerChosen", "PendingPasswordManagerId",
                "AggressiveSleepMigrated", "LowRamMigrated", "BakedUBlockRemoved",
                "LastExtensionUpdateCheck", "LastUpdateCheck", "HistoryClearedAt",
                "History", "HistoryDeleted", "HistoryExcludedUrls", "Downloads", "ClosedTabStack", "ClosedTabTitles",
                "ClosedWindows", "SavedExtraWindows", "BookmarkTombstones", "ReadingListTombstones", "SessionTombstones",
                "LastSyncBookmarkKeys", "LastSyncReadingKeys", "LastSyncSessionKeys",
                "PinFolders", "PageZoomByHost", "CustomCssByHost", "TranslateLangByHost",
                "SiteShortcuts", "SearchEngines", "SiteRules", "ArchivedTabs", "LockPinHash",
                "Notes", "CardName", "CardNumber", "CardSince", "CardNameAsked",
                "DefaultBrowserAsked", "ActiveSpace", "Spaces", "Pins", "PausedAdSites",
                "AllowedProtocolSites", "DarkSites", "ReadingList", "Sessions", "PopupAllowedSites",
                "CustomShortcuts", "CustomUrlShortcuts", "MobileSiteHosts", "KeepAwakeSites", "Bookmarks",
                "PinnedExtensions", "HiddenSelectorsByHost", "GradientStops"
            };
            foreach (var property in typeof(BrowserSettings).GetProperties())
            {
                Type type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
                if (keep.Contains(property.Name) || !property.CanRead || !property.CanWrite
                    || (type != typeof(string) && !type.IsValueType))
                    continue;
                property.SetValue(_settings, property.GetValue(def));
            }
            _settings.GradientStops.Clear();
            foreach (var space in _spaces) space.Theme = null;
            foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();
            LoadSettingsToUi();
            RefreshExtendedSettingsControls();
            RefreshSettingsControlValues();
            RefreshTextureSettingsControls();
            ApplyTheme();
            ApplyLayoutState();
            ApplyNewTabWallpaper();   // clears the wallpaper brush and the Clear buttons
            ApplyGlassBackdrop();     // removes Mica, transparent composition target and extended frame
            ApplyTexture();
            ApplyAdFilterToAllTabs();
            ApplySwipeNavigationToAllTabs();
            ApplyContrastToAllTabs();
            ApplyPhishingProtectionToAllTabs();
            UpdateClipboardListener();
            UpdateHomeButton();
            UpdateMicButton();
            ApplyDownloadSettingsToAllTabs();
            ShowToast("Preferences reset. Restart Lemnis to apply settings marked for restart.");
            QueueSave();
        };

        ColorWheelImage.MouseLeftButtonDown += (s, e) =>
        {
            ColorWheelImage.CaptureMouse();
            PickColorFromWheelPoint(e.GetPosition(ColorWheelImage));
        };
        ColorWheelImage.MouseMove += (s, e) =>
        {
            if (ColorWheelImage.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed)
                PickColorFromWheelPoint(e.GetPosition(ColorWheelImage));
        };
        ColorWheelImage.MouseLeftButtonUp += (_, _) =>
        {
            if (ColorWheelImage.IsMouseCaptured) ColorWheelImage.ReleaseMouseCapture();
        };

        WheelBrightnessSlider.ValueChanged += (_, _) =>
        {
            if (_updatingWheel || _loadingUi) return;
            BuildColorWheelBitmap();
            ApplyActiveWheelColorToTarget();
        };

        WheelTargetCombo.SelectionChanged += (_, _) =>
        {
            if (_updatingWheel || _loadingUi) return;
            SyncWheelToTargetColor();
        };

        GradientAngleSlider.ValueChanged += (_, _) =>
        {
            if (_loadingUi) return;
            _settings.GradientAngle = GradientAngleSlider.Value;
            GradientAngleLabel.Text = $"{_settings.GradientAngle:0}°";
            ApplyTheme();
            QueueSave();
        };
    }

    private void UpdateSettingsSectionVisibility()
    {
        if (SettingsGeneralSection is null) return;
        SettingsGeneralSection.Visibility = NavGeneralRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsAppearanceSection.Visibility = NavAppearanceRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsCssSection.Visibility = NavCssRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsPrivacySection.Visibility = NavPrivacyRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsLayoutSection.Visibility = NavLayoutRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        SettingsHistorySection.Visibility = NavHistoryRadio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildColorWheelBitmap()
    {
        const int size = 180;
        double radius = size / 2.0;
        double val = WheelBrightnessSlider?.Value ?? 0.75;
        var wb = new WriteableBitmap(size, size, 96, 96, PixelFormats.Bgra32, null);
        byte[] pixels = new byte[size * size * 4];

        for (int y = 0; y < size; y++)
        {
            double dy = y + 0.5 - radius;
            for (int x = 0; x < size; x++)
            {
                double dx = x + 0.5 - radius;
                double dist = Math.Sqrt(dx * dx + dy * dy);
                int idx = (y * size + x) * 4;
                if (dist <= radius)
                {
                    double sat = dist / radius;
                    double angleDeg = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360.0) % 360.0;
                    var col = HsvToColor(angleDeg, sat, val);
                    pixels[idx + 0] = col.B;
                    pixels[idx + 1] = col.G;
                    pixels[idx + 2] = col.R;
                    pixels[idx + 3] = 255;
                }
                else
                {
                    pixels[idx + 0] = 0;
                    pixels[idx + 1] = 0;
                    pixels[idx + 2] = 0;
                    pixels[idx + 3] = 0;
                }
            }
        }

        wb.WritePixels(new Int32Rect(0, 0, size, size), pixels, size * 4, 0);
        wb.Freeze();
        ColorWheelImage.Source = wb;
    }

    private void PickColorFromWheelPoint(Point pt)
    {
        const double size = 180.0;
        double radius = size / 2.0;
        double dx = pt.X - radius;
        double dy = pt.Y - radius;
        double dist = Math.Sqrt(dx * dx + dy * dy);
        if (dist > radius)
        {
            dx = dx * radius / dist;
            dy = dy * radius / dist;
            dist = radius;
        }

        double sat = Math.Clamp(dist / radius, 0.0, 1.0);
        double hue = (Math.Atan2(dy, dx) * 180.0 / Math.PI + 360.0) % 360.0;
        double val = WheelBrightnessSlider.Value;
        Color picked = HsvToColor(hue, sat, val);
        string hex = $"#{picked.R:X2}{picked.G:X2}{picked.B:X2}";

        PositionWheelMarker(radius + dx, radius + dy);
        WheelSwatchBorder.Background = new SolidColorBrush(picked);
        WheelHexLabel.Text = hex;

        _loadingUi = true;
        int targetIdx = WheelTargetCombo.SelectedIndex;
        if (targetIdx == 0)
        {
            PrimaryColorBox.Text = hex;
            _settings.PrimaryColor = hex;
        }
        else if (targetIdx == 2)
        {
            AccentColorBox.Text = hex;
            _settings.AccentColor = hex;
        }
        else
        {
            SecondaryColorBox.Text = hex;
            _settings.SecondaryColor = hex;
            if (_current != null && _settings.TintWindowWithSpace)
                _current.ColorHex = hex;
            if (!_settings.UseGradient)
            {
                _settings.UseGradient = true;
                UseGradientCheck.IsChecked = true;
            }
        }
        _settings.ThemePreset = PresetAfterColorEdit();
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        _loadingUi = false;

        ApplyTheme();
        QueueSave();
    }

    private void ApplyActiveWheelColorToTarget()
    {
        string hex = WheelHexLabel.Text;
        if (string.IsNullOrWhiteSpace(hex) || !hex.StartsWith("#")) return;
        _loadingUi = true;
        int targetIdx = WheelTargetCombo.SelectedIndex;
        if (targetIdx == 0) { PrimaryColorBox.Text = hex; _settings.PrimaryColor = hex; }
        else if (targetIdx == 2) { AccentColorBox.Text = hex; _settings.AccentColor = hex; }
        else
        {
            SecondaryColorBox.Text = hex;
            _settings.SecondaryColor = hex;
            if (_current != null && _settings.TintWindowWithSpace) _current.ColorHex = hex;
        }
        _settings.ThemePreset = PresetAfterColorEdit();
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        _loadingUi = false;
        ApplyTheme();
        QueueSave();
    }

    private void SyncWheelToTargetColor()
    {
        int targetIdx = WheelTargetCombo.SelectedIndex;
        string hex = targetIdx == 0 ? _settings.PrimaryColor
                   : targetIdx == 2 ? _settings.AccentColor
                   : _settings.SecondaryColor;
        Color c = ParseColor(hex, Color.FromRgb(0xDF, 0xE8, 0xF5));
        WheelSwatchBorder.Background = new SolidColorBrush(c);
        WheelHexLabel.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        ColorToHsv(c, out double h, out double s, out double v);
        _updatingWheel = true;
        WheelBrightnessSlider.Value = Math.Clamp(v, 0.08, 1.0);
        BuildColorWheelBitmap();
        _updatingWheel = false;

        double radius = 90.0;
        double rad = h * Math.PI / 180.0;
        double dist = s * radius;
        PositionWheelMarker(radius + Math.Cos(rad) * dist, radius + Math.Sin(rad) * dist);
    }

    private void PositionWheelMarker(double x, double y)
    {
        Canvas.SetLeft(ColorWheelMarker, x - ColorWheelMarker.Width / 2.0);
        Canvas.SetTop(ColorWheelMarker, y - ColorWheelMarker.Height / 2.0);
    }

    private static Color HsvToColor(double h, double s, double v)
    {
        h = ((h % 360.0) + 360.0) % 360.0;
        s = Math.Clamp(s, 0.0, 1.0);
        v = Math.Clamp(v, 0.0, 1.0);
        double c = v * s;
        double x = c * (1.0 - Math.Abs((h / 60.0) % 2.0 - 1.0));
        double m = v - c;
        double r1 = 0, g1 = 0, b1 = 0;
        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }
        return Color.FromRgb(
            (byte)Math.Round((r1 + m) * 255.0),
            (byte)Math.Round((g1 + m) * 255.0),
            (byte)Math.Round((b1 + m) * 255.0));
    }

    private static void ColorToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b));
        double min = Math.Min(r, Math.Min(g, b));
        double delta = max - min;
        v = max;
        s = max <= 0.0001 ? 0.0 : delta / max;
        if (delta <= 0.0001) h = 0.0;
        else if (max == r) h = 60.0 * (((g - b) / delta) % 6.0);
        else if (max == g) h = 60.0 * (((b - r) / delta) + 2.0);
        else h = 60.0 * (((r - g) / delta) + 4.0);
        if (h < 0) h += 360.0;
    }
}

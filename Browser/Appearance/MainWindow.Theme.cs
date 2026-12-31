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
    private Panel AddressControlHost => _settings.VerticalTabs ? TopNavArrows : HorizontalAddressActions;

    private void MoveAddressControl(Button? button)
    {
        if (button is null || ReferenceEquals(button.Parent, AddressControlHost)) return;
        (button.Parent as Panel)?.Children.Remove(button);
        AddressControlHost.Children.Add(button);
    }

    // ---------------------------------------------------------------- theme & settings UI

    private static Color ParseColor(string? text, Color fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
                return (Color)ColorConverter.ConvertFromString(text.Trim())!;
        }
        catch
        {
            // use fallback
        }
        return fallback;
    }

    private static string NormalizeColor(string? text, string fallback)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(text))
            {
                var c = (Color)ColorConverter.ConvertFromString(text.Trim())!;
                return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
            }
        }
        catch
        {
            // keep previous value
        }
        return fallback;
    }

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;

    private static Color BlendColor(Color a, Color b, double amountB)
    {
        double t = Math.Clamp(amountB, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }

    private void ApplyTheme()
    {
        StoreThemeInCurrentSpace();   // every theme edit lands here, so the active Space always holds its own copy
        var p = ParseColor(_settings.PrimaryColor, Color.FromRgb(0xF5, 0xF5, 0xF4));
        var s = ParseColor(_settings.SecondaryColor, Color.FromRgb(0xDF, 0xE8, 0xF5));
        var a = ParseColor(_settings.AccentColor, Color.FromRgb(0x17, 0x17, 0x17));
        // colour dots (MainWindow.GradientStops.cs): the person's own colours are used as chosen, no Space tint on top
        var stopColors = ThemeStopColors();
        bool stopsMode = _settings.UseGradient && stopColors.Count > 0;
        bool multiStops = stopsMode && stopColors.Count >= 3;
        if (multiStops) { p = AverageColor(stopColors); s = p; }   // light/dark decisions follow the mix of all dots
        bool lightPrimary = Luma(p) > 0.55;

        // Determine shell tint (either active Space pastel tint or theme secondary)
        Color shellCol = s;
        if (_settings.TintWindowWithSpace && _current != null && !_settings.UseGradient)
        {
            var spCol = _current.DotColor;
            if (!lightPrimary && Luma(spCol) > 0.55)
                shellCol = BlendColor(s, spCol, 0.16);
            else if (lightPrimary && Luma(spCol) <= 0.45)
                shellCol = spCol;
            else
                shellCol = spCol;
        }

        // Gradient + tint: blend the Space colour into both stops, so neither end of the window stays plain white.
        Color gp = p, gs = s;
        if (_settings.TintWindowWithSpace && _current != null && _settings.UseGradient && !stopsMode)
        {
            double amount = lightPrimary ? 0.55 : 0.25;
            gp = BlendColor(p, _current.DotColor, amount);
            gs = BlendColor(s, _current.DotColor, amount);
            shellCol = gs;
        }

        bool lightShell = Luma(shellCol) > 0.52;
        bool veryLightShell = Luma(shellCol) > 0.82;
        var text = lightShell ? Color.FromRgb(0x14, 0x14, 0x16) : Color.FromRgb(0xF2, 0xF2, 0xF2);
        var subtle = lightShell ? Color.FromRgb(0x45, 0x45, 0x4A) : Color.FromRgb(0xB4, 0xB4, 0xBC);
        var card = lightPrimary ? Color.FromRgb(0xFA, 0xFA, 0xFB) : Color.FromRgb(0x23, 0x25, 0x2A);
        var activeTab = veryLightShell
            ? Colors.White
            : (lightShell ? Color.FromArgb(0xEC, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x2A, 0xFF, 0xFF, 0xFF));
        var accentText = Luma(a) > 0.55 ? Color.FromRgb(0x14, 0x14, 0x16) : Colors.White;

        Brush primary = multiStops
            ? MultiStopBrush(stopColors, _settings.GradientAngle, 0xFF)
            : _settings.UseGradient
                ? new LinearGradientBrush(p, s, _settings.GradientAngle)
                : new SolidColorBrush(p);
        _shellIsDark = !lightShell;   // read by ApplyGlassBackdrop (Mica dark-mode flag)
        Color effectiveShell = GlassOn
            ? Color.FromArgb(0xC8, shellCol.R, shellCol.G, shellCol.B)
            : shellCol;
        // Gradient shell: with Glass on, both stops get the same 0xC8 alpha as the solid shell, so Mica shows through the gradient.
        Color shellP = GlassOn ? Color.FromArgb(0xC8, gp.R, gp.G, gp.B) : gp;
        Color shellS = GlassOn ? Color.FromArgb(0xC8, gs.R, gs.G, gs.B) : gs;
        Brush shell = multiStops
            ? MultiStopBrush(stopColors, _settings.GradientAngle, GlassOn ? (byte)0xC8 : (byte)0xFF)
            : _settings.UseGradient
                ? new LinearGradientBrush(shellP, shellS, _settings.GradientAngle)
                : new SolidColorBrush(effectiveShell);

        var res = Application.Current.Resources;
        res["PrimaryBrush"] = primary;
        res["SecondaryBrush"] = new SolidColorBrush(s);
        if (_ready && !_snapTheme && !_settings.UseGradient && res["ShellBrush"] is SolidColorBrush existingShell && !existingShell.IsFrozen)
        {
            existingShell.BeginAnimation(SolidColorBrush.ColorProperty,
                new ColorAnimation(effectiveShell, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
        }
        else
        {
            res["ShellBrush"] = shell;
        }
        res["SurfaceBrush"] = new SolidColorBrush(lightPrimary ? Colors.White : Color.FromRgb(0x1D, 0x1D, 0x1D));
        res["CardBrush"] = new SolidColorBrush(card);
        res["ActiveTabBrush"] = new SolidColorBrush(activeTab);
        res["AccentBrush"] = new SolidColorBrush(a);
        res["AccentTextBrush"] = new SolidColorBrush(accentText);
        res["TextBrush"] = new SolidColorBrush(text);
        res["SubtleBrush"] = new SolidColorBrush(subtle);
        res["ControlBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x14, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x0E, 0, 0, 0) : Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF)));
        res["ControlHoverBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x24, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x1E, 0, 0, 0) : Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)));
        res["BorderSubtleBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x28, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x18, 0, 0, 0) : Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF)));
        res["InputBrush"] = new SolidColorBrush(veryLightShell
            ? Color.FromArgb(0x0D, 0, 0, 0)
            : (lightShell ? Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x40, 0, 0, 0)));

        if (_settings.UseGradient)
        {
            DiaOverlay.Background = Brushes.Transparent;
            ZenOverlay.Background = Brushes.Transparent;
        }
        else if (!_settings.SearchStyle)
        {
            DiaOverlay.SetResourceReference(Border.BackgroundProperty, "PrimaryBrush");
            ZenOverlay.SetResourceReference(Border.BackgroundProperty, "PrimaryBrush");
        }
        ApplySearchStyle();
        if (!_settings.SearchStyle) ApplyNewTabGradient();
        UpdateViewportShellBackground();
        ApplyTexture();
        ApplyCustomTextColor();       // the person's own text colour (Settings > Themes) wins over the automatic one
        ApplyGlassBackdrop();         // dark flag + backdrop follow the final shell colour
        UpdateTopGearColor();         // gear ink follows the gradient corner behind it
        RefreshMembershipCards();     // cards (also the one in an open Settings window) take the new theme colours
        if (DiaGlowBorder.Effect is DropShadowEffect fx) fx.Color = lightPrimary ? Colors.Black : a;
    }

    private void LoadSettingsToUi()
    {
        _loadingUi = true;
        NewTabModeCombo.SelectedItem = _settings.NewTabMode;
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        PrimaryColorBox.Text = _settings.PrimaryColor;
        SecondaryColorBox.Text = _settings.SecondaryColor;
        AccentColorBox.Text = _settings.AccentColor;
        TextColorBox.Text = _settings.TextColor;
        UseGradientCheck.IsChecked = _settings.UseGradient;
        TintWindowWithSpaceCheck.IsChecked = _settings.TintWindowWithSpace;
        GlassWindowCheck.IsChecked = _settings.GlassWindow;
        UseLetterFaviconsCheck.IsChecked = _settings.UseLetterFavicons;
        UseLetterFavicons = _settings.UseLetterFavicons;
        IsolateSpacesCheck.IsChecked = _settings.IsolateSpaceProfiles;
        GeneralAutofillCheck.IsChecked = _settings.GeneralAutofillEnabled;
        GradientAngleSlider.Value = _settings.GradientAngle;
        GradientAngleLabel.Text = $"{_settings.GradientAngle:0}°";
        ProfileModeInfoText.Text = _isolationActive
            ? "Per-Space profile isolation is active (separate data folder per Space)."
            : "Shared profile mode is active.";
        _loadingUi = false;
        if (WheelTargetCombo?.ItemsSource != null) SyncWheelToTargetColor();
    }

    private void ThemePresetCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingUi) return;
        string? name = ThemePresetCombo.SelectedItem as string;
        if (name is null) return;

        _settings.ThemePreset = name;
        if (_settings.GradientStops is { Count: > 0 })
        {
            _settings.GradientStops.Clear();   // choosing a preset replaces the colour dots
            foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();
        }
        if (Presets.TryGetValue(name, out var pr))
        {
            _settings.PrimaryColor = pr.P;
            _settings.SecondaryColor = pr.S;
            _settings.AccentColor = pr.A;
            _loadingUi = true;
            PrimaryColorBox.Text = pr.P;
            SecondaryColorBox.Text = pr.S;
            AccentColorBox.Text = pr.A;
            _loadingUi = false;
        }
        ApplyTheme();
        QueueSave();
    }

    private void CommitColors()
    {
        if (_loadingUi) return;
        string p = NormalizeColor(PrimaryColorBox.Text, _settings.PrimaryColor);
        string s = NormalizeColor(SecondaryColorBox.Text, _settings.SecondaryColor);
        string a = NormalizeColor(AccentColorBox.Text, _settings.AccentColor);
        if (p == _settings.PrimaryColor && s == _settings.SecondaryColor && a == _settings.AccentColor) return;

        _settings.PrimaryColor = p;
        _settings.SecondaryColor = s;
        _settings.AccentColor = a;
        _settings.ThemePreset = PresetAfterColorEdit();

        _loadingUi = true;
        PrimaryColorBox.Text = p;
        SecondaryColorBox.Text = s;
        AccentColorBox.Text = a;
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        _loadingUi = false;

        ApplyTheme();
        QueueSave();
    }

    // A Search preset keeps its look (text, controls, flat overlays) while the edited colours stay on the same light/dark side;
    // the window then follows the Primary box (ground) and the Accent box. Crossing to the other side, or any other preset, becomes Custom.
    private string PresetAfterColorEdit()
    {
        if (_settings.GradientStops is { Count: > 0 })
        {
            _settings.GradientStops.Clear();   // hex boxes / wheel take over from the colour dots
            foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();
        }
        bool light = Luma(ParseColor(_settings.PrimaryColor, Colors.White)) > 0.55;
        if (_settings.ThemePreset == "Search Light" && light) return "Search Light";
        if (_settings.ThemePreset == "Search Dark" && !light) return "Search Dark";
        return "Custom";
    }

    private void SettingsCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_loadingUi) return;
        bool wasIsolated = _settings.IsolateSpaceProfiles;

        _settings.UseGradient = UseGradientCheck.IsChecked == true;
        _settings.TintWindowWithSpace = TintWindowWithSpaceCheck.IsChecked == true;
        _settings.GlassWindow = GlassWindowCheck.IsChecked == true;
        if (_settings.GlassWindow && !MicaSupported)
        {
            // Windows 10 (and Windows 11 before build 22000) has no Mica: say so and put the box back.
            _settings.GlassWindow = false;
            _loadingUi = true;
            GlassWindowCheck.IsChecked = false;
            _loadingUi = false;
            ShowToast("Glass needs Windows 11. This Windows has no Mica backdrop", seconds: 5);
        }
        _settings.UseLetterFavicons = UseLetterFaviconsCheck.IsChecked == true;
        UseLetterFavicons = _settings.UseLetterFavicons;
        _settings.IsolateSpaceProfiles = IsolateSpacesCheck.IsChecked == true;
        _settings.GeneralAutofillEnabled = GeneralAutofillCheck.IsChecked == true;

        ApplyTheme();
        ApplyGlassBackdrop();
        UpdateToolbarState();
        QueueSave();

        if (wasIsolated != _settings.IsolateSpaceProfiles)
        {
            MessageBox.Show(this, "Profile isolation changes take effect the next time Lemnis starts.",
                "Lemnis", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void ApplyLayoutState(bool animate = false)
    {
        bool sidebarOn = _settings.SidebarVisible;
        bool wide = _settings.WideSidebar;
        bool vertical = _settings.VerticalTabs;
        bool sidebarVisible = sidebarOn && vertical;

        Sidebar.Visibility = sidebarVisible ? Visibility.Visible : Visibility.Collapsed;
        GridLength targetWidth;
        if (!sidebarVisible)
        {
            SidebarColumn.MinWidth = 0;
            SidebarColumn.MaxWidth = double.PositiveInfinity;
            targetWidth = new GridLength(0);
            SidebarSplitterCol.Width = new GridLength(0);
            SidebarSplitter.Visibility = Visibility.Collapsed;
        }
        else if (wide)
        {
            double w = Math.Clamp(_settings.SidebarWidth <= 0 ? 252 : _settings.SidebarWidth, 170, 460);
            SidebarColumn.MinWidth = 60;
            SidebarColumn.MaxWidth = 460;
            targetWidth = new GridLength(w);
            SidebarSplitterCol.Width = new GridLength(6);
            SidebarSplitter.Visibility = Visibility.Visible;
            Sidebar.Padding = new Thickness(10, 2, 4, 10);
        }
        else
        {
            SidebarColumn.MinWidth = 60;
            SidebarColumn.MaxWidth = 460;
            targetWidth = new GridLength(60);
            SidebarSplitterCol.Width = new GridLength(6);
            SidebarSplitter.Visibility = Visibility.Visible;
            Sidebar.Padding = new Thickness(8, 2, 2, 10);
        }

        if (animate && _ready && SidebarColumn.Width.IsAbsolute)
        {
            var anim = new GridLengthAnimation
            {
                From = SidebarColumn.Width,
                To = targetWidth,
                Duration = TimeSpan.FromMilliseconds(190),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            };
            anim.Completed += (_, _) => SidebarColumn.Width = targetWidth;
            SidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, anim);
        }
        else
        {
            SidebarColumn.BeginAnimation(ColumnDefinition.WidthProperty, null);
            SidebarColumn.Width = targetWidth;
        }

        SidebarWidePanel.Visibility = wide ? Visibility.Visible : Visibility.Collapsed;
        SidebarIconsPanel.Visibility = wide ? Visibility.Collapsed : Visibility.Visible;

        HorizontalTabBar.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        SidebarTabsPanel.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
        HorizontalAddressRow.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        HorizontalPinsRow.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        SidebarToggleBtn.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
        PlaceSiteInfoButton(horizontal: !vertical);
        MoveAddressControl(_homeButton);
        MoveAddressControl(_micButton);
        MoveAddressControl(_pageMenuButton);

        // Nav arrows sit in top strip except when in Icons-Only mode (which has its own vertical nav stack)
        bool showTopNavArrows = vertical && (!sidebarVisible || wide);
        TopNavArrows.Visibility = showTopNavArrows ? Visibility.Visible : Visibility.Collapsed;

        // The horizontal layout gets its own full-width Chrome-style navigation and pinned-site rows.
        bool sidebarAddressVisible = sidebarVisible && wide;
        bool hasTopAddressBar = _topAddressBar != null && vertical;
        CompactAddressHost.Visibility = !hasTopAddressBar && !sidebarAddressVisible && vertical ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Visibility = vertical && sidebarAddressVisible && !hasTopAddressBar ? Visibility.Visible : Visibility.Collapsed;
        if (IconBackBtn.Parent is FrameworkElement iconNavStack)
            iconNavStack.Visibility = vertical && !hasTopAddressBar ? Visibility.Visible : Visibility.Collapsed;

        ViewportOuterFrame.Margin = sidebarVisible ? new Thickness(0, 0, 10, 10) : new Thickness(10, 0, 10, 10);

        ApplySplitLayout();
        UpdateToolbarState();
        UpdateMediaControllerUi();
        ApplySearchStyle();
        TopStripRow.Height = new GridLength(!vertical ? 104 : _settings.SearchStyle ? 34 : 38);
    }

    private void ToggleSidebar()
    {
        _settings.SidebarVisible = !_settings.SidebarVisible;
        ApplyLayoutState(animate: true);
        QueueSave();
    }

    private void UpdateBadge()
    {
        int n = _active?.BlockedCount ?? 0;
        Badge.Visibility = _settings.AdsEnabled && n > 0 ? Visibility.Visible : Visibility.Collapsed;
        BadgeText.Text = n > 99 ? "99+" : n.ToString();
    }

    private void UpdateToolbarState()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        bool ads = _settings.AdsEnabled;
        AdIcon.Text = ads ? "🛡" : "⚠";
        AdLabel.Text = ads ? "Ads blocked" : "Ads allowed";
        UpdateBadge();

        bool paused = host.Length > 0 && _settings.PausedAdSites.Contains(host);
        PauseIcon.Text = paused ? "▶" : "⏸";
        PauseLabel.Text = paused ? "Resume on site" : "Pause on site";

        bool dark = host.Length > 0 && _settings.DarkSites.Contains(host);
        DarkIcon.Text = dark ? "☀" : "🌙";
        DarkLabel.Text = dark ? "Dark: on" : "Dark: off";
        QuickDarkIcon.Text = dark ? "☀" : "☾";
        UpdateDarkModeDockButton(dark);

        bool keep = host.Length > 0 && _settings.KeepAwakeSites.Contains(host);
        KeepAwakeLabel.Text = keep ? "Keep awake: on" : "Keep awake: off";

        SplitViewLabel.Text = SplitLabelText();
        TabLayoutLabel.Text = _settings.VerticalTabs ? "Tabs: side" : "Tabs: top";
        SidebarSplitLabel.Text = _settings.WideSidebar ? "Sidebar: wide" : "Sidebar: icons";

        string profile = _isolationActive
            ? "Isolated · " + (_current?.Name ?? "")
            : (_current?.Name ?? "Default") + " · Shared profile";
        if (_isolationActive != _settings.IsolateSpaceProfiles) profile += " (restart to apply)";
        ProfileModeText.Text = profile;
        HorizontalProfileModeText.Text = profile;
        HorizontalProfileModeText.Visibility = _settings.VerticalTabs ? Visibility.Collapsed : Visibility.Visible;
        UpdateToolbarExtras();
    }
}

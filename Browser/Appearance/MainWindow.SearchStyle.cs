using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;

namespace Lemnis;

// The look of searchbrowser.app: white ground, traffic-light dots (top right, as on Windows), a plain tab column with a hairline,
// the page edge to edge, no toolbar. Values follow Design.swift in driceroland/Search.
// Turn off with "SearchStyle": false in settings.json (restart).
public partial class MainWindow
{
    private static readonly BitmapSource BrandMarkSource = LoadBrandMarkSource();
    private static readonly BrandMarkData BrandMarkPixels = LoadBrandMarkPixels();

    private sealed record BrandMarkData(int Width, int Height, byte[] Alpha, float[] Shade);

    private Border? _hairline;
    private Button? _slidersButton;
    private Button? _topSettingsButton;   // small gear next to the three window dots (top bar only)
    private DockPanel? _topAddressBar;
    private TextBox? _topAddressBox;
    private Button? _topBackBtn;
    private Button? _topForwardBtn;
    private Button? _topReloadBtn;

    private void ApplySearchStyle()
    {
        if (!_settings.SearchStyle) return;
        BuildSearchChrome();
        BuildSearchSettings();

        // colours (only for the two "Search" presets, so other themes still work)
        if (_settings.ThemePreset.StartsWith("Search") && !_settings.UseGradient)
        {
            bool dark = _settings.ThemePreset == "Search Dark";
            _shellIsDark = dark;
            var res = Application.Current.Resources;
            void Set(string key, string light, string night) =>
                res[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? night : light));
            // Shell: the plain Search ground, but still honouring "Tint window with active Space" and "Glass" (both used to be wiped out here).
            // The ground is the Primary colour box (white / #1C1C1C by default), so what the box shows is what the window paints.
            var ground = ParseColor(_settings.PrimaryColor, dark ? Color.FromRgb(0x1C, 0x1C, 0x1C) : Colors.White);
            var baseShell = ground;
            var shellCol = _settings.TintWindowWithSpace && _current != null
                ? BlendColor(baseShell, _current.DotColor, dark ? 0.24 : 0.17)
                : baseShell;
            byte shellAlpha = GlassOn ? (byte)0xC8 : (byte)0xFF;
            res["ShellBrush"] = new SolidColorBrush(Color.FromArgb(shellAlpha, shellCol.R, shellCol.G, shellCol.B));
            res["SurfaceBrush"] = new SolidColorBrush(ground);
            Set("TextBrush", "#171717", "#EDEDED");
            Set("SubtleBrush", "#8C8C8C", "#949494");
            Set("ActiveTabBrush", "#EFEFEF", "#2D2D2D");
            Set("ControlBrush", "#F6F6F6", "#262626");
            Set("ControlHoverBrush", "#EFEFEF", "#2D2D2D");
            Set("BorderSubtleBrush", "#E8E8E8", "#333333");
        }

        ApplyCustomTextColor();   // the Search presets set TextBrush above; a chosen text colour must survive that

        // blank tab and overlays: plain ground, one quiet field
        foreach (var overlay in new[] { SettingsOverlay, ZenOverlay, DiaOverlay, PeekOverlay, SetupOverlay })
        {
            if (!(ReferenceEquals(overlay, SettingsOverlay) && _settingsBackdropOn))
                overlay.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
            overlay.CornerRadius = new CornerRadius(0);
        }
        // the wallpaper layers inside the start pages must be square too, or the image corners are clipped round
        ZenWallpaperLayer.CornerRadius = new CornerRadius(0);
        DiaWallpaperLayer.CornerRadius = new CornerRadius(0);
        ZenTextureLayer.CornerRadius = new CornerRadius(0);
        DiaTextureLayer.CornerRadius = new CornerRadius(0);
        ApplyNewTabGradient();
        DiaGlowBorder.Effect = null;
        DiaGlowBorder.CornerRadius = new CornerRadius(12);
        DiaGlowBorder.BorderThickness = new Thickness(1);
        DiaGlowBorder.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

        // page edge to edge
        ViewportOuterFrame.Margin = new Thickness(0);
        ViewportOuterFrame.CornerRadius = new CornerRadius(0);
        ViewportOuterFrame.BorderThickness = new Thickness(0);
        WebArea.Margin = new Thickness(0);
        Dispatcher.BeginInvoke(RefreshBookmarkBar);
        SpaceStripe.Visibility = Visibility.Collapsed;
        TopStripRow.Height = new GridLength(_settings.VerticalTabs ? 34 : 104);

        bool column = _settings.SidebarVisible && _settings.VerticalTabs;
        _hairline!.Visibility = column ? Visibility.Visible : Visibility.Collapsed;
        _hairline!.Opacity = _settings.UseGradient ? 0.18 : 1.0;
        HorizontalTabBar.Margin = new Thickness(0, 0, TopBarControlsWidth, 0);
        if (_topAddressBar != null)
        {
            _topAddressBar.Visibility = _settings.VerticalTabs ? Visibility.Visible : Visibility.Collapsed;
            _topAddressBar.Margin = new Thickness(10, 0, TopBarControlsWidth + 10, 0);
        }
        ToastPill.Margin = new Thickness(0, 0, TopBarControlsWidth, 0);
    }

    // Reserve room for the profile label, gear, and traffic-light window controls in horizontal mode.
    private double TopBarControlsWidth => 110 + (_settings.VerticalTabs ? 0 : 150);

    // The browser's gradient colours (theme colours, or a teal default). Shared by the new tab screen and the membership card.
    private (Color Start, Color End, double Angle, bool Dark) BrowserGradientColors()
    {
        bool dark = Luma(ParseColor(_settings.PrimaryColor, Colors.White)) <= 0.55;
        var start = ParseColor(_settings.UseGradient ? _settings.PrimaryColor : dark ? "#1E1E1E" : "#FFFFFF", Colors.Black);
        var end = ParseColor(_settings.UseGradient ? _settings.SecondaryColor : dark ? "#0B7E9C" : "#CDEBF3", Colors.Black);
        double angle = _settings.UseGradient ? _settings.GradientAngle : 90;
        return (start, end, angle, dark);
    }

    // New tab screen lets the Window's single continuous ShellBrush flow seamlessly through the top bar, sidebar, and page.
    private void ApplyNewTabGradient()
    {
        var (start, end, angle, _) = BrowserGradientColors();
        if (_settings.UseGradient)
        {
            DiaOverlay.Background = Brushes.Transparent;
            ZenOverlay.Background = Brushes.Transparent;
        }
        else
        {
            var dotColors = ThemeStopColors();
            Brush page = dotColors.Count >= 3
                ? MultiStopBrush(dotColors, angle, 0xFF)
                : new LinearGradientBrush(start, end, angle);
            DiaOverlay.Background = page;
            ZenOverlay.Background = page;
        }
        var markColors = BrandMarkGradientColors();
        Color markSurface = (Application.Current.TryFindResource("CardBrush") as SolidColorBrush)?.Color ?? Colors.White;
        var mark = CreateGradientBrandMark(EnsureGradientContrast(markColors, markSurface));
        NewTabLogoMark.Source = mark;
        BrandMarkSmall.Source = mark;
        SetupBrandMark.Source = mark;
        UpdateWindowBrandIcon(markColors);
    }

    private static BitmapSource LoadBrandMarkSource()
    {
        var bitmap = new BitmapImage();
        bitmap.BeginInit();
        bitmap.UriSource = new Uri("pack://application:,,,/browser_logo_mark.png", UriKind.Absolute);
        bitmap.CacheOption = BitmapCacheOption.OnLoad;
        bitmap.EndInit();
        bitmap.Freeze();
        return bitmap;
    }

    private static BrandMarkData LoadBrandMarkPixels()
    {
        var source = new FormatConvertedBitmap(BrandMarkSource, PixelFormats.Bgra32, null, 0);
        int width = source.PixelWidth;
        int height = source.PixelHeight;
        int stride = width * 4;
        var pixels = new byte[stride * height];
        var luminance = new double[width * height];
        var alpha = new byte[width * height];
        var shade = new float[width * height];
        source.CopyPixels(pixels, stride, 0);

        const double paperLuma = 243;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int pixel = y * width + x;
                int index = pixel * 4;
                luminance[pixel] = 0.114 * pixels[index] + 0.587 * pixels[index + 1] + 0.299 * pixels[index + 2];
                alpha[pixel] = pixels[index + 3];
            }
        }

        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int pixel = y * width + x;
                if (alpha[pixel] == 0) continue;

                double neighborhood = 0;
                double totalWeight = 0;
                for (int dy = -1; dy <= 1; dy++)
                {
                    int sampleY = y + dy;
                    if (sampleY < 0 || sampleY >= height) continue;
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int sampleX = x + dx;
                        if (sampleX < 0 || sampleX >= width || alpha[sampleY * width + sampleX] == 0) continue;
                        double weight = dx == 0 && dy == 0 ? 4 : dx == 0 || dy == 0 ? 2 : 1;
                        neighborhood += luminance[sampleY * width + sampleX] * weight;
                        totalWeight += weight;
                    }
                }

                double detail = luminance[pixel] + 1.4 * (luminance[pixel] - neighborhood / totalWeight);
                shade[pixel] = (float)(0.82 + 0.18 * Math.Clamp(detail / paperLuma, 0, 1));
            }
        }

        return new BrandMarkData(width, height, alpha, shade);
    }

    private Color[] BrandMarkGradientColors()
    {
        var colors = ThemeStopColors();
        if (colors.Count < 2)
        {
            var (start, end, _, _) = BrowserGradientColors();
            colors = new List<Color> { start, end };
        }
        return colors.ToArray();
    }

    private static BitmapSource CreateGradientBrandMark(IReadOnlyList<Color> colors)
    {
        var data = BrandMarkPixels;
        int width = data.Width;
        int height = data.Height;
        int stride = width * 4;
        var tinted = new byte[stride * height];
        var gradient = new Color[width];
        for (int x = 0; x < width; x++)
        {
            gradient[x] = InterpolateGradient(colors, x / (double)Math.Max(1, width - 1));
        }

        for (int pixel = 0; pixel < data.Alpha.Length; pixel++)
        {
            byte alpha = data.Alpha[pixel];
            if (alpha == 0) continue;
            int index = pixel * 4;
            Color color = gradient[pixel % width];
            float shade = data.Shade[pixel];
            tinted[index] = (byte)(color.B * shade);
            tinted[index + 1] = (byte)(color.G * shade);
            tinted[index + 2] = (byte)(color.R * shade);
            tinted[index + 3] = alpha;
        }

        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, tinted, stride);
        result.Freeze();
        return result;
    }

    private static Color[] EnsureGradientContrast(IReadOnlyList<Color> colors, Color surface)
    {
        const double minimumContrast = 4.5;
        Color target = ContrastRatio(Colors.White, surface) > ContrastRatio(Colors.Black, surface)
            ? Colors.White
            : Colors.Black;
        var adjusted = new Color[colors.Count];
        for (int i = 0; i < colors.Count; i++)
        {
            Color foreground = colors[i];
            if (ContrastRatio(foreground, surface) >= minimumContrast)
            {
                adjusted[i] = foreground;
                continue;
            }

            double low = 0;
            double high = 1;
            for (int attempt = 0; attempt < 10; attempt++)
            {
                double amount = (low + high) * 0.5;
                if (ContrastRatio(BlendColor(foreground, target, amount), surface) >= minimumContrast)
                    high = amount;
                else
                    low = amount;
            }
            adjusted[i] = BlendColor(foreground, target, high);
        }
        return adjusted;
    }

    private static double ContrastRatio(Color first, Color second)
    {
        double firstLuma = RelativeLuminance(first);
        double secondLuma = RelativeLuminance(second);
        return (Math.Max(firstLuma, secondLuma) + 0.05) / (Math.Min(firstLuma, secondLuma) + 0.05);
    }

    private static double RelativeLuminance(Color color)
    {
        static double Linear(byte channel)
        {
            double value = channel / 255.0;
            return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
    }

    private static Color InterpolateGradient(IReadOnlyList<Color> colors, double position)
    {
        double location = position * (colors.Count - 1);
        int first = Math.Min((int)location, colors.Count - 2);
        double mix = location - first;
        Color start = colors[first];
        Color end = colors[first + 1];
        return Color.FromRgb(
            (byte)(start.R + (end.R - start.R) * mix),
            (byte)(start.G + (end.G - start.G) * mix),
            (byte)(start.B + (end.B - start.B) * mix));
    }

    private void UpdateWindowBrandIcon(IReadOnlyList<Color> colors)
    {
        const int size = 256;
        Color iconSurface = Color.FromRgb(0x16, 0x19, 0x2C);
        BitmapSource mark = CreateGradientBrandMark(EnsureGradientContrast(colors, iconSurface));
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var background = new LinearGradientBrush(Color.FromRgb(0x0D, 0x17, 0x2A), Color.FromRgb(0x20, 0x1A, 0x3B), 135);
            var outline = new Pen(new SolidColorBrush(Color.FromArgb(0x50, 0xA8, 0xB6, 0xD4)), 2);
            dc.DrawRoundedRectangle(background, outline, new Rect(4, 4, size - 8, size - 8), 52, 52);
            dc.DrawImage(mark, new Rect(18, 64, 220, 129));
        }

        var icon = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        icon.Render(visual);
        icon.Freeze();
        Icon = icon;
    }

    /// <summary>The new-tab background and gradient logo used by extra windows (Ctrl+N).</summary>
    internal (Brush Page, BitmapSource Mark) NewTabLook(Brush markSurface)
    {
        var (start, end, angle, _) = BrowserGradientColors();
        var dotColors = ThemeStopColors();
        Brush page = _settings.UseGradient && dotColors.Count >= 3
            ? MultiStopBrush(dotColors, angle, 0xFF)
            : new LinearGradientBrush(start, end, angle);
        Color surface = markSurface is SolidColorBrush solid ? solid.Color : Colors.White;
        BitmapSource mark = CreateGradientBrandMark(EnsureGradientContrast(BrandMarkGradientColors(), surface));
        return (page, mark);
    }

    private void BuildSearchChrome()
    {
        if (_hairline != null) return;

        // hairline down the right edge of the tab column (below the top bar so it never slices through top nav buttons)
        _hairline = new Border { HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false, BorderThickness = new Thickness(0, 0, 1, 0) };
        _hairline.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
        Grid.SetRow(_hairline, 1);
        Root.Children.Add(_hairline);
        Sidebar.SizeChanged += (_, e) => _hairline.Width = e.NewSize.Width;
        _hairline.Width = Sidebar.ActualWidth;

        // toolbar goes away (shortcuts still do everything); the toast stays
        if (SidebarToggleBtn.Parent is FrameworkElement left) left.Visibility = Visibility.Collapsed;
        if (CloseButton.Parent is Panel right)
            foreach (UIElement child in right.Children)
                if (child != ToastPill) child.Visibility = Visibility.Collapsed;

        var lights = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 3, 6, 0)
        };

        // small settings gear, left of the dots. GhostButton takes its colours from the theme resources, so it follows theme changes;
        // while Settings is open it stays lit, and a second click closes Settings again.
        _topSettingsButton = new Button
        {
            Content = "\uE713",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 12.5,
            Width = 22,
            Height = 22,
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Settings (Ctrl+,)",
            Style = (Style)FindResource("GhostButton"),
            VerticalAlignment = VerticalAlignment.Center
        };
        _topSettingsButton.Click += async (_, _) =>
        {
            if (SettingsOverlay.Visibility == Visibility.Visible) CloseOverlaysToPage();
            else await TryHandleAddressCommandAsync(">settings");
        };
        SettingsOverlay.IsVisibleChanged += (_, _) => UpdateTopSettingsButtonState();
        if (HorizontalProfileModeText.Parent is Panel profileParent)
            profileParent.Children.Remove(HorizontalProfileModeText);
        HorizontalProfileModeText.Visibility = _settings.VerticalTabs ? Visibility.Collapsed : Visibility.Visible;
        lights.Children.Add(HorizontalProfileModeText);
        lights.Children.Add(_topSettingsButton);
        lights.Children.Add(Light("#FEBC2E", "Minimize", () => WindowState = WindowState.Minimized));
        lights.Children.Add(Light("#28C840", "Maximize", () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized));
        lights.Children.Add(Light("#FF5F57", "Close", () => Close()));
        ToastPill.Margin = new Thickness(0, 0, TopBarControlsWidth, 0);
        Root.Children.Add(lights);
        UpdateTopSettingsButtonState();
        UpdateTopGearColor();

        // Top navigation buttons (Back, Forward, Reload) + Address bar in the top strip alongside min/max/close
        _topAddressBar = new DockPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, TopBarControlsWidth + 10, 0),
        };
        Grid.SetRow(_topAddressBar, 0);
        WindowChrome.SetIsHitTestVisibleInChrome(_topAddressBar, true);

        var navPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0),
        };
        Button MakeTopNavBtn(string content, string tip, RoutedEventHandler onClick)
        {
            var b = new Button
            {
                Content = content,
                ToolTip = tip,
                Width = 26,
                Height = 24,
                FontSize = 13,
                Padding = new Thickness(0),
                Style = (Style)FindResource("GhostButton"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            WindowChrome.SetIsHitTestVisibleInChrome(b, true);
            b.Click += onClick;
            return b;
        }
        _topBackBtn = MakeTopNavBtn("←", "Back (Alt+Left)", (_, _) => GoBackActive());
        _topForwardBtn = MakeTopNavBtn("→", "Forward (Alt+Right)", (_, _) => GoForwardActive());
        _topReloadBtn = MakeTopNavBtn("⟳", "Reload (Ctrl+R)", (_, _) => ReloadActive());
        navPanel.Children.Add(_topBackBtn);
        navPanel.Children.Add(_topForwardBtn);
        navPanel.Children.Add(_topReloadBtn);
        DockPanel.SetDock(navPanel, Dock.Left);
        _topAddressBar.Children.Add(navPanel);

        _topAddressBox = new TextBox
        {
            Height = 22,
            Padding = new Thickness(10, 0, 10, 0),
            FontSize = 12,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ToolTip = "Search or enter URL (Ctrl+L)",
            Text = _active?.Url ?? "",
        };
        _topAddressBox.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        _topAddressBox.SetResourceReference(System.Windows.Controls.Primitives.TextBoxBase.CaretBrushProperty, "TextBrush");
        WindowChrome.SetIsHitTestVisibleInChrome(_topAddressBox, true);
        WireAddressInput(_topAddressBox);

        var addrPill = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Height = 24,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 640,
            MinWidth = 60,
            VerticalAlignment = VerticalAlignment.Center,
            Child = _topAddressBox,
        };
        addrPill.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        addrPill.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
        WindowChrome.SetIsHitTestVisibleInChrome(addrPill, true);
        _topAddressBar.Children.Add(addrPill);
        Root.Children.Add(_topAddressBar);
        UpdateNavButtons();

        // address field only while typing (Ctrl+L), as in Search
        if (AddressBox.Parent is Grid row && row.Parent is FrameworkElement pill)
        {
            pill.Visibility = Visibility.Collapsed;
            AddressBox.LostKeyboardFocus += (_, _) => pill.Visibility = Visibility.Collapsed;
        }

        // settings sliders, bottom left
        if (Sidebar.Child is Grid host)
        {
            _slidersButton = new Button { Content = "\uE9E9", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), ToolTip = "Settings (Ctrl+,)", Style = (Style)FindResource("GhostButton"), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            _slidersButton.Click += async (_, _) => await TryHandleAddressCommandAsync(">settings");
            host.Children.Add(_slidersButton);
            BuildExtensionDock(host);   // puzzle button + pinned extension icons (MainWindow.ExtDock.cs)
            SidebarWidePanel.Margin = new Thickness(0, 0, 0, 30);
        }
    }

    // Closes the overlays and, on a blank tab, puts the start page back instead of leaving an empty page.
    private void CloseOverlaysToPage()
    {
        CloseOverlays();
        if (_active != null && string.IsNullOrEmpty(_active.Url)) ShowStartPage();
    }

    private void UpdateTopSettingsButtonState()
    {
        if (_topSettingsButton == null) return;
        if (SettingsOverlay.IsVisible) _topSettingsButton.SetResourceReference(Control.BackgroundProperty, "ControlHoverBrush");
        else _topSettingsButton.ClearValue(Control.BackgroundProperty);
    }

    // With a gradient theme the corner behind the gear can be lighter or darker than the theme's text colour assumes
    // (that colour is picked from one end of the gradient). So the gear picks its own ink from the colour at the top right.
    private void UpdateTopGearColor()
    {
        if (_topSettingsButton == null) return;
        if (!_settings.UseGradient)
        {
            _topSettingsButton.ClearValue(Control.ForegroundProperty);   // back to the style: TextBrush, which already fits a solid shell
            return;
        }
        var p = ParseColor(_settings.PrimaryColor, Colors.White);
        var s = ParseColor(_settings.SecondaryColor, Colors.White);
        double rad = _settings.GradientAngle * Math.PI / 180.0;
        double cos = Math.Cos(rad), sin = Math.Sin(rad);
        double t = 0.5 + 0.5 * (cos - sin) / Math.Max(0.001, Math.Abs(cos) + Math.Abs(sin));   // where the top-right corner sits on the gradient line
        var corner = BlendColor(p, s, Math.Clamp(t, 0.0, 1.0));
        var ink = Luma(corner) > 0.55 ? Color.FromRgb(0x14, 0x14, 0x16) : Color.FromRgb(0xF2, 0xF2, 0xF2);
        _topSettingsButton.Foreground = new SolidColorBrush(ink);
    }

    private void ShowAddressPill()
    {
        if (AddressBox.Parent is Grid row && row.Parent is FrameworkElement pill)
        {
            pill.Visibility = Visibility.Visible;
            pill.UpdateLayout();
        }
    }

    private static Button Light(string color, string tip, System.Action click)
    {
        var dot = new FrameworkElementFactory(typeof(Ellipse));
        dot.SetValue(Shape.FillProperty, new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)));
        var b = new Button { Width = 12, Height = 12, Margin = new Thickness(0, 0, 8, 0), ToolTip = tip, Focusable = false, Cursor = Cursors.Hand, Template = new ControlTemplate(typeof(Button)) { VisualTree = dot } };
        WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        b.Click += (_, _) => click();
        return b;
    }
}

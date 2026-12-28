using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Lemnis;

// Theme colours "like Zen": a row of colour dots with a + button. One colour tints the whole window, two to four
// colours blend into a gradient (angle slider included). The editor lives in the sidebar colour popover and in
// Settings > Themes; both stay in sync. The list is saved in settings.json as "GradientStops".
//
// How it plugs into the older theme code:
//  - Primary colour = first dot, Secondary colour = last dot, UseGradient = true. So every place that already
//    reads those (text contrast, new tab page, Mica, cards) keeps working with two colours.
//  - With three or four dots ApplyTheme() paints the real multi-stop brush (MultiStopBrush below).
//  - Any manual change of the old theme controls (preset list, hex boxes, wheel) clears the dots again.
public partial class MainWindow
{
    private const int MaxGradientStops = 4;
    private static readonly string[] GradientSeedColors = { "#8EC5FF", "#FFB6C9", "#C3A6FF", "#FFD58E" };
    private readonly List<Action> _gradientEditorRefreshers = new();
    private string _presetBeforeGradient = "Search Light";

    private void InitGradientEditors()
    {
        try
        {
            _settings.GradientStops ??= new List<string>();
            GradientEditorHost.Children.Clear();
            GradientEditorHost.Children.Add(BuildGradientEditor(compact: true));
        }
        catch { }
    }

    // ---------------------------------------------------------------- brush helpers used by ApplyTheme / new tab page

    private List<Color> ThemeStopColors()
    {
        var list = new List<Color>();
        foreach (var hex in _settings.GradientStops ?? new List<string>())
        {
            if (list.Count >= MaxGradientStops) break;
            list.Add(ParseColor(hex, Colors.White));
        }
        return list;
    }

    private static Color AverageColor(IList<Color> colors)
    {
        if (colors.Count == 0) return Colors.White;
        double r = 0, g = 0, b = 0;
        foreach (var c in colors) { r += c.R; g += c.G; b += c.B; }
        return Color.FromRgb((byte)Math.Round(r / colors.Count), (byte)Math.Round(g / colors.Count), (byte)Math.Round(b / colors.Count));
    }

    private static Brush MultiStopBrush(IList<Color> colors, double angle, byte alpha)
    {
        var stops = new GradientStopCollection();
        for (int i = 0; i < colors.Count; i++)
        {
            var c = colors[i];
            stops.Add(new GradientStop(Color.FromArgb(alpha, c.R, c.G, c.B), colors.Count == 1 ? 0 : (double)i / (colors.Count - 1)));
        }
        return new LinearGradientBrush(stops, angle);
    }

    // ---------------------------------------------------------------- changing the list

    /// <summary>Writes the dot list into the older theme settings and repaints. <paramref name="repaintEditors"/> false while a colour is being dragged.</summary>
    private void CommitGradientStops(bool repaintEditors = true)
    {
        var st = _settings.GradientStops ??= new List<string>();
        _loadingUi = true;
        try
        {
            if (st.Count == 0)
            {
                // all dots removed: back to the preset the person had before
                string name = Presets.ContainsKey(_presetBeforeGradient) ? _presetBeforeGradient : "Search Light";
                _settings.ThemePreset = name;
                _settings.UseGradient = false;
                if (Presets.TryGetValue(name, out var pr))
                {
                    _settings.PrimaryColor = pr.P;
                    _settings.SecondaryColor = pr.S;
                    _settings.AccentColor = pr.A;
                    AccentColorBox.Text = pr.A;
                }
            }
            else
            {
                if (_settings.ThemePreset != "Custom") _presetBeforeGradient = _settings.ThemePreset;
                _settings.PrimaryColor = st[0];
                _settings.SecondaryColor = st[^1];
                _settings.UseGradient = true;
                _settings.ThemePreset = "Custom";
            }
            PrimaryColorBox.Text = _settings.PrimaryColor;
            SecondaryColorBox.Text = _settings.SecondaryColor;
            UseGradientCheck.IsChecked = _settings.UseGradient;
            ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        }
        finally { _loadingUi = false; }

        ApplyTheme();
        QueueSave();
        if (repaintEditors) foreach (var refresh in _gradientEditorRefreshers.ToArray()) refresh();
    }

    // ---------------------------------------------------------------- colour maths (own copies, so this file stands alone)

    private static (double H, double S, double V) GsToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 1e-9)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max <= 1e-9 ? 0 : d / max, max);
    }

    private static string GsHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    // ---------------------------------------------------------------- the editor control

    private FrameworkElement BuildGradientEditor(bool compact)
    {
        int selected = 0;
        double hue = 210, sat = 0.5, val = 1.0;
        bool syncing = false;
        Action? selfRefresh = null;

        var root = new StackPanel();

        // header
        var header = new DockPanel { Margin = new Thickness(0, 2, 0, 6) };
        var title = new TextBlock { Text = "Theme gradient", FontWeight = FontWeights.SemiBold, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
        var hint = new TextBlock { Text = "1 to 4 colours", FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        DockPanel.SetDock(hint, Dock.Right);
        header.Children.Add(hint);
        header.Children.Add(title);
        root.Children.Add(header);

        // dots + plus
        var dots = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        root.Children.Add(dots);

        // picker (saturation/brightness square + hue strip + hex + remove)
        var pickerBox = new StackPanel { Visibility = Visibility.Collapsed };
        var sv = new Grid { Height = compact ? 104 : 140, Cursor = Cursors.Cross, Background = Brushes.Transparent, SnapsToDevicePixels = true };
        var svHue = new Border { CornerRadius = new CornerRadius(8) };
        var svWhite = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(1, 0),
                GradientStops = { new GradientStop(Colors.White, 0), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) }
            }
        };
        var svBlack = new Border
        {
            CornerRadius = new CornerRadius(8),
            Background = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
                GradientStops = { new GradientStop(Color.FromArgb(0, 0, 0, 0), 0), new GradientStop(Colors.Black, 1) }
            }
        };
        var svMarker = new Ellipse { Width = 13, Height = 13, Stroke = Brushes.White, StrokeThickness = 2, Fill = Brushes.Transparent, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.6 } };
        sv.Children.Add(svHue); sv.Children.Add(svWhite); sv.Children.Add(svBlack); sv.Children.Add(svMarker);
        pickerBox.Children.Add(sv);

        var rainbow = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 6; i++) rainbow.GradientStops.Add(new GradientStop(GsHsv2Color(i * 60.0), i / 6.0));
        var hueBar = new Grid { Height = 14, Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand, Background = Brushes.Transparent };
        hueBar.Children.Add(new Border { CornerRadius = new CornerRadius(7), Background = rainbow });
        var hueMarker = new Ellipse { Width = 14, Height = 14, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false,
            HorizontalAlignment = HorizontalAlignment.Left,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 3, ShadowDepth = 0, Opacity = 0.6 } };
        hueBar.Children.Add(hueMarker);
        pickerBox.Children.Add(hueBar);

        var hexRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        var removeBtn = new Button { Content = "Remove", Padding = new Thickness(10, 4, 10, 4), FontSize = 11.5, Style = (Style)FindResource("ToolButton"), Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(removeBtn, Dock.Right);
        var hexBox = new TextBox { Height = 28, FontSize = 12, Padding = new Thickness(8, 3, 8, 3), MaxLength = 9, VerticalContentAlignment = VerticalAlignment.Center };
        hexRow.Children.Add(removeBtn);
        hexRow.Children.Add(hexBox);
        pickerBox.Children.Add(hexRow);
        root.Children.Add(pickerBox);

        // angle (two or more colours)
        var angleRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0), Visibility = Visibility.Collapsed };
        var angleLabel = new TextBlock { Text = "Angle", FontSize = 11.5, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        angleLabel.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        DockPanel.SetDock(angleLabel, Dock.Left);
        var angle = new Slider { Minimum = 0, Maximum = 360, SmallChange = 5, LargeChange = 30, VerticalAlignment = VerticalAlignment.Center };
        angleRow.Children.Add(angleLabel);
        angleRow.Children.Add(angle);
        root.Children.Add(angleRow);

        // ---- helpers (closures over the state above)

        Color Current()
        {
            var st = _settings.GradientStops;
            return selected >= 0 && selected < st.Count ? ParseColor(st[selected], Colors.White) : Colors.White;
        }

        void PlaceMarkers()
        {
            double w = Math.Max(1, sv.ActualWidth), h = Math.Max(1, sv.ActualHeight);
            svMarker.Margin = new Thickness(sat * w - 6.5, (1 - val) * h - 6.5, 0, 0);
            double bw = Math.Max(1, hueBar.ActualWidth);
            hueMarker.Margin = new Thickness(Math.Clamp(hue / 360.0, 0, 1) * (bw - 14), 0, 0, 0);
            svHue.Background = new SolidColorBrush(HsvToColor(hue, 1, 1));
        }

        void Rebuild()
        {
            syncing = true;
            var st = _settings.GradientStops ??= new List<string>();
            if (selected >= st.Count) selected = st.Count - 1;
            if (selected < 0 && st.Count > 0) selected = 0;

            dots.Children.Clear();
            for (int i = 0; i < st.Count; i++)
            {
                int idx = i;
                var dot = new Border
                {
                    Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 8, 4), Cursor = Cursors.Hand,
                    Background = new SolidColorBrush(ParseColor(st[i], Colors.White)),
                    BorderThickness = new Thickness(i == selected ? 2.5 : 1),
                    ToolTip = $"Colour {i + 1}: click to edit"
                };
                if (i == selected) dot.SetResourceReference(Border.BorderBrushProperty, "TextBrush");
                else dot.BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0));
                dot.MouseLeftButtonUp += (_, _) => { selected = idx; Rebuild(); };
                dots.Children.Add(dot);
            }
            if (st.Count < MaxGradientStops)
            {
                var plus = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 8, 4), Cursor = Cursors.Hand,
                    BorderThickness = new Thickness(1), ToolTip = st.Count == 0 ? "Add a colour" : "Add another colour (up to 4)" };
                plus.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
                plus.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
                var glyph = new TextBlock { Text = "+", FontSize = 17, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) };
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                plus.Child = glyph;
                plus.MouseEnter += (_, _) => plus.SetResourceReference(Border.BackgroundProperty, "ControlHoverBrush");
                plus.MouseLeave += (_, _) => plus.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
                plus.MouseLeftButtonUp += (_, _) =>
                {
                    var list = _settings.GradientStops ??= new List<string>();
                    if (list.Count >= MaxGradientStops) return;
                    string seed = GradientSeedColors[list.Count % GradientSeedColors.Length];
                    list.Add(seed);
                    selected = list.Count - 1;
                    CommitGradientStops();
                };
                dots.Children.Add(plus);
            }

            bool any = st.Count > 0 && selected >= 0;
            pickerBox.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
            angleRow.Visibility = st.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
            angle.Value = _settings.GradientAngle;
            if (any)
            {
                var c = Current();
                (hue, sat, val) = GsToHsv(c);
                hexBox.Text = GsHex(c);
                Dispatcher.BeginInvoke(new Action(PlaceMarkers), System.Windows.Threading.DispatcherPriority.Loaded);
            }
            syncing = false;
        }

        void SetFromHsv()
        {
            var st = _settings.GradientStops;
            if (selected < 0 || selected >= st.Count) return;
            var c = HsvToColor(hue, sat, val);
            st[selected] = GsHex(c);
            syncing = true;
            hexBox.Text = st[selected];
            if (selected < dots.Children.Count && dots.Children[selected] is Border b) b.Background = new SolidColorBrush(c);
            syncing = false;
            PlaceMarkers();
            CommitGradientStops(repaintEditors: false);
            // keep the other editor (sidebar / settings) in step, but not this one while the mouse is down
            foreach (var refresh in _gradientEditorRefreshers.ToArray()) if (!ReferenceEquals(refresh, selfRefresh)) refresh();
        }

        void PickSv(MouseEventArgs e)
        {
            var p = e.GetPosition(sv);
            sat = Math.Clamp(p.X / Math.Max(1, sv.ActualWidth), 0, 1);
            val = 1 - Math.Clamp(p.Y / Math.Max(1, sv.ActualHeight), 0, 1);
            SetFromHsv();
        }

        void PickHue(MouseEventArgs e)
        {
            var p = e.GetPosition(hueBar);
            hue = Math.Clamp(p.X / Math.Max(1, hueBar.ActualWidth), 0, 1) * 359.9;
            SetFromHsv();
        }

        sv.MouseLeftButtonDown += (_, e) => { sv.CaptureMouse(); PickSv(e); };
        sv.MouseMove += (_, e) => { if (sv.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) PickSv(e); };
        sv.MouseLeftButtonUp += (_, _) => { if (sv.IsMouseCaptured) sv.ReleaseMouseCapture(); };
        hueBar.MouseLeftButtonDown += (_, e) => { hueBar.CaptureMouse(); PickHue(e); };
        hueBar.MouseMove += (_, e) => { if (hueBar.IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) PickHue(e); };
        hueBar.MouseLeftButtonUp += (_, _) => { if (hueBar.IsMouseCaptured) hueBar.ReleaseMouseCapture(); };
        sv.SizeChanged += (_, _) => PlaceMarkers();
        hueBar.SizeChanged += (_, _) => PlaceMarkers();

        void CommitHex()
        {
            if (syncing) return;
            var st = _settings.GradientStops;
            if (selected < 0 || selected >= st.Count) return;
            string norm = NormalizeColor(hexBox.Text, st[selected]);
            if (string.Equals(norm, st[selected], StringComparison.OrdinalIgnoreCase)) { hexBox.Text = st[selected]; return; }
            st[selected] = norm;
            CommitGradientStops();
        }
        hexBox.LostFocus += (_, _) => CommitHex();
        hexBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { CommitHex(); e.Handled = true; } };

        removeBtn.Click += (_, _) =>
        {
            var st = _settings.GradientStops;
            if (selected < 0 || selected >= st.Count) return;
            st.RemoveAt(selected);
            selected = Math.Min(selected, st.Count - 1);
            CommitGradientStops();
        };

        angle.ValueChanged += (_, _) =>
        {
            if (syncing) return;
            _settings.GradientAngle = Math.Round(angle.Value);
            _loadingUi = true;
            GradientAngleSlider.Value = _settings.GradientAngle;
            GradientAngleLabel.Text = $"{_settings.GradientAngle:0}°";
            _loadingUi = false;
            ApplyTheme();
            QueueSave();
        };

        selfRefresh = Rebuild;
        _gradientEditorRefreshers.Add(selfRefresh);
        Rebuild();
        return root;
    }

    private static Color GsHsv2Color(double h) => HsvToColor(h, 1, 1);
}

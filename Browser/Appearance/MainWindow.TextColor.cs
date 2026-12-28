using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Lemnis;

// Settings > Themes > "Text Hex": the colour of the browser's own written text (tab titles, address bar, menus, settings).
// Empty = automatic (ApplyTheme picks dark or light text to fit the window colour, as before).
// ApplyCustomTextColor() runs after ApplyTheme()/ApplySearchStyle() have set TextBrush and SubtleBrush, and replaces both.
// Web page content is not touched. Saved in settings.json as "TextColor".
public partial class MainWindow
{
    private void WireTextColor()
    {
        TextColorBox.LostFocus += (s, e) => CommitTextColor();
        TextColorBox.KeyDown += (s, e) => { if (e.Key == Key.Enter) CommitTextColor(); };
        TextColorAutoBtn.Click += (s, e) =>
        {
            _settings.TextColor = "";
            _loadingUi = true;
            TextColorBox.Text = "";
            _loadingUi = false;
            ApplyTheme();
            QueueSave();
        };
    }

    private void CommitTextColor()
    {
        if (_loadingUi) return;
        string typed = TextColorBox.Text?.Trim() ?? "";
        string value = typed.Length == 0 ? "" : NormalizeColor(typed, _settings.TextColor);
        if (value == _settings.TextColor) { _loadingUi = true; TextColorBox.Text = value; _loadingUi = false; return; }
        _settings.TextColor = value;
        _loadingUi = true;
        TextColorBox.Text = value;   // shows the cleaned #RRGGBB, or the old value again if the typed text was not a colour
        _loadingUi = false;
        ApplyTheme();
        QueueSave();
    }

    private void ApplyCustomTextColor()
    {
        if (string.IsNullOrWhiteSpace(_settings.TextColor))
        {
            ScheduleSidebarContrastUpdate();
            return;
        }
        var c = ParseColor(_settings.TextColor, Colors.Transparent);
        if (c == Colors.Transparent) return;
        var res = Application.Current.Resources;
        res["TextBrush"] = new SolidColorBrush(c);
        res["SubtleBrush"] = new SolidColorBrush(Color.FromArgb(0xB8, c.R, c.G, c.B));   // secondary labels: the same colour, a little softer
        ClearSidebarContrastOverrides();
    }

    private static readonly SolidColorBrush ContrastDarkText = FreezeBrush(Color.FromRgb(0x18, 0x18, 0x1B));
    private static readonly SolidColorBrush ContrastLightText = FreezeBrush(Color.FromRgb(0xF4, 0xF4, 0xF5));
    private bool _contrastWired;
    private bool _contrastQueued;

    private static SolidColorBrush FreezeBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private void WireSidebarContrast()
    {
        if (_contrastWired) return;
        _contrastWired = true;
        SidebarTabsScroll.ScrollChanged += (_, _) => ScheduleSidebarContrastUpdate();
        SidebarTabsScroll.SizeChanged += (_, _) => ScheduleSidebarContrastUpdate();
        TabList.LayoutUpdated += (_, _) => ScheduleSidebarContrastUpdate();
    }

    private void ScheduleSidebarContrastUpdate()
    {
        WireSidebarContrast();
        if (_contrastQueued) return;
        _contrastQueued = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            _contrastQueued = false;
            UpdateSidebarItemContrast();
        }));
    }

    private void ClearSidebarContrastOverrides()
    {
        for (int i = 0; i < TabList.Items.Count; i++)
        {
            if (TabList.ItemContainerGenerator.ContainerFromIndex(i) is ListBoxItem item)
                item.ClearValue(Control.ForegroundProperty);
        }
    }

    private static Color SampleGradientAt(LinearGradientBrush lgb, Point normPt)
    {
        var stops = lgb.GradientStops.OrderBy(s => s.Offset).ToList();
        if (stops.Count == 0) return Colors.Gray;
        if (stops.Count == 1) return stops[0].Color;

        double dx = lgb.EndPoint.X - lgb.StartPoint.X;
        double dy = lgb.EndPoint.Y - lgb.StartPoint.Y;
        double len2 = dx * dx + dy * dy;
        double t = len2 < 1e-6 ? 0.5 : ((normPt.X - lgb.StartPoint.X) * dx + (normPt.Y - lgb.StartPoint.Y) * dy) / len2;
        t = Math.Clamp(t, 0.0, 1.0);

        for (int i = 0; i < stops.Count - 1; i++)
        {
            var a = stops[i];
            var b = stops[i + 1];
            if (t >= a.Offset && t <= b.Offset)
            {
                double span = b.Offset - a.Offset;
                double f = span < 1e-6 ? 0 : (t - a.Offset) / span;
                return Color.FromRgb(
                    (byte)Math.Round(a.Color.R + (b.Color.R - a.Color.R) * f),
                    (byte)Math.Round(a.Color.G + (b.Color.G - a.Color.G) * f),
                    (byte)Math.Round(a.Color.B + (b.Color.B - a.Color.B) * f));
            }
        }
        return t <= stops[0].Offset ? stops[0].Color : stops[^1].Color;
    }

    private void UpdateSidebarItemContrast()
    {
        if (!string.IsNullOrWhiteSpace(_settings.TextColor)) { ClearSidebarContrastOverrides(); return; }
        Brush? bgBrush = Application.Current.TryFindResource("ShellBrush") as Brush ?? Root.Background;
        if (bgBrush is not LinearGradientBrush lgb || Root.ActualWidth <= 0 || Root.ActualHeight <= 0)
        {
            ClearSidebarContrastOverrides();
            return;
        }
        for (int i = 0; i < TabList.Items.Count; i++)
        {
            if (TabList.ItemContainerGenerator.ContainerFromIndex(i) is not ListBoxItem item || !item.IsVisible) continue;
            try
            {
                Point pt = item.TranslatePoint(new Point(item.ActualWidth * 0.5, item.ActualHeight * 0.5), Root);
                Point norm = new Point(Math.Clamp(pt.X / Root.ActualWidth, 0, 1), Math.Clamp(pt.Y / Root.ActualHeight, 0, 1));
                Color c = SampleGradientAt(lgb, norm);
                double l = (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
                item.Foreground = l > 0.52 ? ContrastDarkText : ContrastLightText;
            }
            catch { }
        }
    }
}

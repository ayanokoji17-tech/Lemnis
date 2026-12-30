using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lemnis;

// Background texture: 24 procedural textures laid over the shell and new-tab background, beneath browser controls.
// The web page itself is left alone.
// The sidebar colour popover and Settings > Themes select textures; the settings panel also controls strength.
// Every texture is generated in code with no image files.
public partial class MainWindow
{
    private Border? _textureLayer;
    private ComboBox? _textureCombo;
    private ComboBox? _sidebarTextureCombo;
    private Slider? _textureSlider;
    private static readonly string[] TextureNames =
    {
        "None",
        "Noise",
        "Grain",
        "Paper",
        "Matte",
        "Glossy",
        "Marble",
        "Concrete",
        "Terrazzo",
        "Brushed Metal",
        "Carbon Fiber",
        "Denim",
        "Linen",
        "Wood",
        "Cork",
        "Stripes",
        "Horizontal Stripes",
        "Diagonal Stripes",
        "Grid",
        "Crosshatch",
        "Dots",
        "Checker",
        "Herringbone",
        "Honeycomb",
        "Wave"
    };
    private static readonly Dictionary<string, Brush> TextureBrushes = new();

    private void BuildTextureUi()
    {
        _textureLayer = new Border { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Grid.SetRow(_textureLayer, 0);
        Grid.SetRowSpan(_textureLayer, 2);
        Root.Children.Insert(0, _textureLayer);

        _textureCombo = new ComboBox { Margin = new Thickness(0, 4, 0, 6) };
        foreach (var n in TextureNames) _textureCombo.Items.Add(n);
        _sidebarTextureCombo = SidebarTextureCombo;
        foreach (var n in TextureNames) _sidebarTextureCombo.Items.Add(n);
        if (_settings.BackgroundTexture == "Waves") _settings.BackgroundTexture = "Wave";
        string cur = TextureNames.Contains(_settings.BackgroundTexture) ? _settings.BackgroundTexture : "None";
        _textureCombo.SelectedItem = cur;
        _sidebarTextureCombo.SelectedItem = cur;
        _textureSlider = new Slider
        {
            Minimum = 5, Maximum = 100, Value = Math.Clamp(_settings.TextureStrength, 5, 100), TickFrequency = 5,
            IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 12),
        };

        _textureCombo.SelectionChanged += (_, _) =>
        {
            if (_textureCombo.SelectedItem is string s) SetBackgroundTexture(s);
        };
        _sidebarTextureCombo.SelectionChanged += (_, _) =>
        {
            if (_sidebarTextureCombo.SelectedItem is string s) SetBackgroundTexture(s);
        };
        _textureSlider.ValueChanged += (_, _) =>
        {
            _settings.TextureStrength = (int)_textureSlider.Value;
            foreach (var w in AllWindows.ToList()) w.ApplyTexture();
            QueueSave();
        };
        ApplyTexture();
    }

    private FrameworkElement BuildTextureSettingsControl()
    {
        var panel = new StackPanel();
        var label = new TextBlock { Text = "Texture strength (window shell and start page)", FontSize = 12 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        panel.Children.Add(_textureCombo!);
        panel.Children.Add(label);
        panel.Children.Add(_textureSlider!);
        return panel;
    }

    private void RefreshTextureSettingsControls()
    {
        if (_textureCombo == null || _textureSlider == null) return;
        string texture = TextureNames.Contains(_settings.BackgroundTexture) ? _settings.BackgroundTexture : "None";
        _textureCombo.SelectedItem = texture;
        _sidebarTextureCombo!.SelectedItem = texture;
        _textureSlider.Value = Math.Clamp(_settings.TextureStrength, 5, 100);
    }

    private void SetBackgroundTexture(string texture)
    {
        if (!TextureNames.Contains(texture) || _settings.BackgroundTexture == texture) return;
        _settings.BackgroundTexture = texture;
        if (_textureCombo?.SelectedItem as string != texture) _textureCombo!.SelectedItem = texture;
        if (_sidebarTextureCombo?.SelectedItem as string != texture) _sidebarTextureCombo!.SelectedItem = texture;
        foreach (var w in AllWindows.ToList()) w.ApplyTexture();
        QueueSave();
    }

    internal void ApplyTexture()
    {
        if (_textureLayer == null) return;
        string kind = _settings.BackgroundTexture ?? "None";
        double strength = Math.Clamp(_settings.TextureStrength, 0, 100) / 100.0;
        if (kind == "None" || !TextureNames.Contains(kind) || strength <= 0)
        {
            _textureLayer.Background = null;
            _textureLayer.Visibility = Visibility.Collapsed;
            DiaTextureLayer.Background = null;
            DiaTextureLayer.Visibility = Visibility.Collapsed;
            ZenTextureLayer.Background = null;
            ZenTextureLayer.Visibility = Visibility.Collapsed;
            UpdateViewportShellBackground();
            return;
        }
        if (!TextureBrushes.TryGetValue(kind, out var brush))
        {
            brush = kind == "Glossy" ? MakeGlossBrush() : MakeTileBrush(kind);
            TextureBrushes[kind] = brush;
        }
        _textureLayer.Background = brush;
        _textureLayer.Opacity = strength;
        _textureLayer.Visibility = Visibility.Visible;
        DiaTextureLayer.Background = brush;
        DiaTextureLayer.Opacity = strength;
        DiaTextureLayer.Visibility = Visibility.Visible;
        ZenTextureLayer.Background = brush;
        ZenTextureLayer.Opacity = strength;
        ZenTextureLayer.Visibility = Visibility.Visible;
        UpdateViewportShellBackground();
    }

    private void UpdateViewportShellBackground()
    {
        if (_settings.UseGradient)
            ViewportOuterFrame.SetResourceReference(Border.BackgroundProperty, "ShellBrush");
        else
            ViewportOuterFrame.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
    }

    private static Brush MakeGlossBrush()
    {
        // a diagonal sheen across the top-left, a soft shade at the bottom-right: the look of a glossy surface
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x64, 0xFF, 0xFF, 0xFF), 0.00));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF), 0.34));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.38));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), 0.60));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x2E, 0x00, 0x00, 0x00), 1.00));
        g.Freeze();
        return g;
    }

    private static Brush MakeTileBrush(string kind)
    {
        var tile = MakeTextureTile(kind);
        var b = new ImageBrush(tile)
        {
            TileMode = TileMode.Tile,
            ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, tile.PixelWidth, tile.PixelHeight),
            Stretch = Stretch.Fill,
        };
        bool crisp = kind is "Noise" or "Grain" or "Grid" or "Stripes" or "Horizontal Stripes" or "Checker" or "Denim" or "Linen";
        RenderOptions.SetBitmapScalingMode(b, crisp ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.Linear);
        b.Freeze();
        return b;
    }

    private static void PutPixel(byte[] px, int w, int x, int y, byte gray, byte alpha)
    {
        x = ((x % w) + w) % w;
        y = ((y % w) + w) % w;
        int i = (y * w + x) * 4;
        byte c = (byte)(gray * alpha / 255);   // premultiplied
        px[i] = c; px[i + 1] = c; px[i + 2] = c; px[i + 3] = alpha;
    }

    private static void PutColorPixel(byte[] px, int w, int x, int y, byte r, byte g, byte b, byte alpha)
    {
        x = ((x % w) + w) % w;
        y = ((y % w) + w) % w;
        int i = (y * w + x) * 4;
        px[i] = (byte)(b * alpha / 255);
        px[i + 1] = (byte)(g * alpha / 255);
        px[i + 2] = (byte)(r * alpha / 255);
        px[i + 3] = alpha;
    }

    private static double PeriodicNoise(double u, double v)
    {
        // u, v in [0, 2*PI) -> seamlessly tiles in both axes
        double n =
            0.50 * Math.Sin(u * 2 + Math.Cos(v * 2) * 1.4) +
            0.25 * Math.Sin(v * 4 + Math.Sin(u * 3) * 1.1) +
            0.15 * Math.Cos(u * 5 - v * 3 + Math.Sin(v * 5) * 0.7) +
            0.10 * Math.Sin((u + v) * 6);
        return n; // roughly [-1, 1]
    }

    private static BitmapSource MakeTextureTile(string kind)
    {
        int w;
        byte[] px;
        switch (kind)
        {
            case "Grain":
            {
                var rnd = new Random(22);
                int half = 96;
                w = half * 2;
                px = new byte[w * w * 4];
                for (int y = 0; y < half; y++)
                    for (int x = 0; x < half; x++)
                    {
                        int v = rnd.Next(256);
                        byte g = (byte)(v >= 128 ? 255 : 0);
                        byte a = (byte)(v >= 128 ? (v - 128) * 0.9 : (127 - v) * 0.9);
                        for (int dy = 0; dy < 2; dy++)
                            for (int dx = 0; dx < 2; dx++)
                                PutPixel(px, w, x * 2 + dx, y * 2 + dy, g, a);
                    }
                break;
            }
            case "Paper":
            {
                var rnd = new Random(33);
                w = 256;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                        PutPixel(px, w, x, y, 238, (byte)(8 + rnd.Next(14)));
                for (int f = 0; f < 280; f++)
                {
                    double x = rnd.NextDouble() * w, y = rnd.NextDouble() * w, ang = rnd.NextDouble() * Math.PI * 2;
                    int len = 5 + rnd.Next(14);
                    byte gray = (byte)(80 + rnd.Next(60));
                    byte alpha = (byte)(26 + rnd.Next(34));
                    for (int t = 0; t < len; t++)
                        PutPixel(px, w, (int)(x + Math.Cos(ang) * t), (int)(y + Math.Sin(ang) * t), gray, alpha);
                }
                break;
            }
            case "Matte":
            {
                var rnd = new Random(44);
                w = 128;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                        PutPixel(px, w, x, y, (byte)(145 + rnd.Next(-18, 19)), (byte)(24 + rnd.Next(16)));
                break;
            }
            case "Marble":
            {
                w = 256;
                px = new byte[w * w * 4];
                double twoPi = Math.PI * 2;
                for (int y = 0; y < w; y++)
                {
                    double v = y * twoPi / w;
                    for (int x = 0; x < w; x++)
                    {
                        double u = x * twoPi / w;
                        double turb = PeriodicNoise(u, v) * 2.2 + PeriodicNoise(u * 2, v * 2) * 0.65;
                        double vein = Math.Abs(Math.Sin(u * 1.0 + v * 2.0 + turb));
                        double sharp = Math.Pow(1.0 - vein, 5.0);
                        double soft = Math.Pow(1.0 - vein, 1.5);
                        byte gray = (byte)(sharp > 0.35 ? 255 : 200);
                        byte alpha = (byte)Math.Clamp((int)(soft * 30 + sharp * 78), 0, 120);
                        PutPixel(px, w, x, y, gray, alpha);
                    }
                }
                break;
            }
            case "Denim":
            {
                var rnd = new Random(55);
                w = 128;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                {
                    int rowJitter = rnd.Next(-8, 9);
                    for (int x = 0; x < w; x++)
                    {
                        int twill = (x + y) % 4;
                        bool ridge = twill == 0 || twill == 1;
                        int jitter = rnd.Next(-10, 11) + rowJitter / 2;
                        if (ridge)
                            PutColorPixel(px, w, x, y, 220, 232, 255, (byte)Math.Clamp(34 + jitter, 14, 58));
                        else
                            PutColorPixel(px, w, x, y, 18, 28, 52, (byte)Math.Clamp(42 + jitter, 18, 68));
                    }
                }
                break;
            }
            case "Stripes":
            {
                w = 32;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (x < 6) PutPixel(px, w, x, y, 255, 36);
                        else if (x >= 16 && x < 18) PutPixel(px, w, x, y, 0, 24);
                    }
                break;
            }
            case "Horizontal Stripes":
            {
                w = 32;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (y < 6) PutPixel(px, w, x, y, 255, 36);
                        else if (y >= 16 && y < 18) PutPixel(px, w, x, y, 0, 24);
                    }
                break;
            }
            case "Diagonal Stripes":
            {
                w = 32;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int d = (x + y) % 16;
                        if (d < 4) PutPixel(px, w, x, y, 255, 34);
                        else if (d == 8 || d == 9) PutPixel(px, w, x, y, 0, 22);
                    }
                break;
            }
            case "Linen":
            {
                var rnd = new Random(66);
                w = 64;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        bool h = (y % 4) < 2;
                        bool v = (x % 4) < 2;
                        int n = rnd.Next(-8, 9);
                        if (h && v) PutPixel(px, w, x, y, 255, (byte)Math.Clamp(32 + n, 12, 54));
                        else if (h || v) PutPixel(px, w, x, y, 180, (byte)Math.Clamp(18 + n, 6, 36));
                        else PutPixel(px, w, x, y, 0, (byte)Math.Clamp(22 + n, 8, 40));
                    }
                break;
            }
            case "Carbon Fiber":
            {
                w = 16;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int bx = x % 8, by = y % 8;
                        bool cell = ((x / 8) + (y / 8)) % 2 == 0;
                        double shade = cell ? (bx / 7.0) : (by / 7.0);
                        byte g = (byte)(shade > 0.5 ? 255 : 0);
                        byte a = (byte)(Math.Abs(shade - 0.5) * 110 + 18);
                        PutPixel(px, w, x, y, g, a);
                    }
                break;
            }
            case "Brushed Metal":
            {
                var rnd = new Random(77);
                w = 256;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                {
                    byte baseG = (byte)(rnd.Next(2) == 0 ? 255 : 0);
                    byte baseA = (byte)(8 + rnd.Next(26));
                    for (int x = 0; x < w; x++)
                    {
                        int delta = rnd.Next(-6, 7);
                        PutPixel(px, w, x, y, baseG, (byte)Math.Clamp(baseA + delta, 2, 46));
                    }
                }
                break;
            }
            case "Grid":
            {
                w = 32;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (x == 0 || y == 0) PutPixel(px, w, x, y, 255, 48);
                    }
                break;
            }
            case "Crosshatch":
            {
                w = 24;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        bool a = (x + y) % 12 == 0;
                        bool b = ((x - y) % 12 + 12) % 12 == 0;
                        if (a || b) PutPixel(px, w, x, y, 255, (byte)(a && b ? 54 : 30));
                    }
                break;
            }
            case "Dots":
            {
                w = 24;
                px = new byte[w * w * 4];
                double cx = 12, cy = 12;
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double dx = x - cx, dy = y - cy;
                        double d = Math.Sqrt(dx * dx + dy * dy);
                        if (d < 3.2)
                            PutPixel(px, w, x, y, 255, (byte)Math.Clamp((int)((3.2 - d) * 32), 0, 56));
                    }
                break;
            }
            case "Checker":
            {
                w = 32;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        bool on = ((x / 16) + (y / 16)) % 2 == 0;
                        if (on) PutPixel(px, w, x, y, 255, 24);
                        else PutPixel(px, w, x, y, 0, 14);
                    }
                break;
            }
            case "Herringbone":
            {
                w = 32;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int col = (x / 16) % 2;
                        int v = col == 0 ? (x % 16 + y) % 8 : (15 - (x % 16) + y) % 8;
                        if (v < 2) PutPixel(px, w, x, y, 255, 36);
                        else if (v == 4) PutPixel(px, w, x, y, 0, 20);
                    }
                break;
            }
            case "Honeycomb":
            {
                w = 64;
                px = new byte[w * w * 4];
                double r = 16.0;
                double h = Math.Sqrt(3) * r * 0.5;
                var centers = new List<(double X, double Y)>();
                for (int row = -1; row <= 5; row++)
                    for (int col = -1; col <= 5; col++)
                        centers.Add((col * 1.5 * r, row * 2 * h + (col % 2 == 0 ? 0 : h)));

                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double d1 = double.MaxValue, d2 = double.MaxValue;
                        foreach (var c in centers)
                        {
                            double d = Math.Sqrt((x - c.X) * (x - c.X) + (y - c.Y) * (y - c.Y));
                            if (d < d1) { d2 = d1; d1 = d; }
                            else if (d < d2) d2 = d;
                        }
                        if (Math.Abs(d2 - d1) < 1.8)
                            PutPixel(px, w, x, y, 255, 42);
                    }
                break;
            }
            case "Wave":
            {
                w = 128;
                px = new byte[w * w * 4];
                double twoPi = Math.PI * 2;
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        double u = x * twoPi / w;
                        double wave = Math.Sin(u * 2) * 8.0;
                        double phase = (((y + wave) % 16.0) + 16.0) % 16.0;
                        if (phase < 2.4)
                            PutPixel(px, w, x, y, 255, (byte)(38 - phase * 10));
                    }
                break;
            }
            case "Wood":
            {
                w = 256;
                px = new byte[w * w * 4];
                double twoPi = Math.PI * 2;
                for (int y = 0; y < w; y++)
                {
                    double v = y * twoPi / w;
                    for (int x = 0; x < w; x++)
                    {
                        double u = x * twoPi / w;
                        double ring = Math.Sin(v * 6.0 + Math.Sin(u * 2.0) * 1.6 + PeriodicNoise(u, v) * 0.9);
                        byte g = (byte)(ring >= 0 ? 255 : 0);
                        byte a = (byte)(Math.Abs(ring) * 32);
                        PutPixel(px, w, x, y, g, a);
                    }
                }
                break;
            }
            case "Concrete":
            {
                var rnd = new Random(88);
                w = 256;
                px = new byte[w * w * 4];
                double twoPi = Math.PI * 2;
                for (int y = 0; y < w; y++)
                {
                    double v = y * twoPi / w;
                    for (int x = 0; x < w; x++)
                    {
                        double u = x * twoPi / w;
                        double n = PeriodicNoise(u * 2, v * 2) * 0.5 + 0.5;
                        int speck = rnd.Next(256) < 22 ? 22 : 0;
                        PutPixel(px, w, x, y, (byte)(n > 0.5 ? 210 : 40), (byte)Math.Clamp((int)(n * 28 + speck), 4, 62));
                    }
                }
                break;
            }
            case "Terrazzo":
            {
                var rnd = new Random(99);
                w = 256;
                px = new byte[w * w * 4];
                (byte R, byte G, byte B)[] palette =
                {
                    (244, 244, 245), (148, 163, 184), (251, 191, 36),
                    (244, 114, 182), (56, 189, 248), (52, 211, 153)
                };
                for (int i = 0; i < 65; i++)
                {
                    var col = palette[rnd.Next(palette.Length)];
                    int cx = rnd.Next(w), cy = rnd.Next(w);
                    int rx = 3 + rnd.Next(8), ry = 2 + rnd.Next(7);
                    byte alpha = (byte)(38 + rnd.Next(46));
                    for (int dy = -ry; dy <= ry; dy++)
                        for (int dx = -rx; dx <= rx; dx++)
                            if ((dx * dx) / (double)(rx * rx) + (dy * dy) / (double)(ry * ry) <= 1.0)
                                PutColorPixel(px, w, cx + dx, cy + dy, col.R, col.G, col.B, alpha);
                }
                break;
            }
            case "Cork":
            {
                var rnd = new Random(111);
                w = 192;
                px = new byte[w * w * 4];
                for (int i = 0; i < 520; i++)
                {
                    int cx = rnd.Next(w), cy = rnd.Next(w);
                    int r = 1 + rnd.Next(5);
                    bool light = rnd.Next(2) == 0;
                    byte alpha = (byte)(18 + rnd.Next(36));
                    for (int dy = -r; dy <= r; dy++)
                        for (int dx = -r; dx <= r; dx++)
                            if (dx * dx + dy * dy <= r * r)
                                PutColorPixel(px, w, cx + dx, cy + dy,
                                    (byte)(light ? 215 : 110), (byte)(light ? 178 : 78), (byte)(light ? 128 : 44), alpha);
                }
                break;
            }
            default:
            {
                // Noise: fine black and white static
                var rnd = new Random(11);
                w = 128;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int v = rnd.Next(256);
                        PutPixel(px, w, x, y, (byte)(v >= 128 ? 255 : 0), (byte)(v >= 128 ? (v - 128) * 0.85 : (127 - v) * 0.85));
                    }
                break;
            }
        }
        var bmp = BitmapSource.Create(w, w, 96, 96, PixelFormats.Pbgra32, null, px, w * 4);
        bmp.Freeze();
        return bmp;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Lemnis;

// Background texture: Noise, Grain, Paper, Matte or Glossy, laid over the window background, the sidebar and the new tab page
// (everything that is drawn by Lemnis; the web page itself is the engine's and is left alone). Settings > Appearance picks the kind
// and the strength. The textures are made in code (no image files): a small tile of random pixels that repeats, or a gradient for Glossy.
public partial class MainWindow
{
    private Border? _textureLayer;
    private ComboBox? _textureCombo;
    private Slider? _textureSlider;
    private static readonly string[] TextureNames = { "None", "Noise", "Grain", "Paper", "Matte", "Glossy" };
    private static readonly Dictionary<string, Brush> TextureBrushes = new();

    private void BuildTextureUi()
    {
        _textureLayer = new Border { IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Grid.SetRow(_textureLayer, 0);
        Grid.SetRowSpan(_textureLayer, 2);
        Panel.SetZIndex(_textureLayer, 40);   // above the sidebar and the new tab page, below the island
        Root.Children.Add(_textureLayer);

        var head = new TextBlock { Text = "Background texture", FontSize = 12, Margin = new Thickness(0, 2, 0, 0) };
        head.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        _textureCombo = new ComboBox { Margin = new Thickness(0, 4, 0, 6) };
        foreach (var n in TextureNames) _textureCombo.Items.Add(n);
        string cur = TextureNames.Contains(_settings.BackgroundTexture) ? _settings.BackgroundTexture : "None";
        _textureCombo.SelectedItem = cur;
        var strengthLabel = new TextBlock { Text = "Texture strength (also on the sidebar and new tab page)", FontSize = 12 };
        strengthLabel.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        _textureSlider = new Slider
        {
            Minimum = 5, Maximum = 100, Value = Math.Clamp(_settings.TextureStrength, 5, 100), TickFrequency = 5,
            IsSnapToTickEnabled = true, Margin = new Thickness(0, 2, 0, 12),
        };

        int at = SettingsAppearanceSection.Children.IndexOf(UseLetterFaviconsCheck);
        at = at < 0 ? SettingsAppearanceSection.Children.Count : at + 1;
        SettingsAppearanceSection.Children.Insert(at, _textureSlider);
        SettingsAppearanceSection.Children.Insert(at, strengthLabel);
        SettingsAppearanceSection.Children.Insert(at, _textureCombo);
        SettingsAppearanceSection.Children.Insert(at, head);

        _textureCombo.SelectionChanged += (_, _) =>
        {
            if (_textureCombo.SelectedItem is not string s) return;
            _settings.BackgroundTexture = s;
            foreach (var w in AllWindows.ToList()) w.ApplyTexture();
            QueueSave();
        };
        _textureSlider.ValueChanged += (_, _) =>
        {
            _settings.TextureStrength = (int)_textureSlider.Value;
            foreach (var w in AllWindows.ToList()) w.ApplyTexture();
            QueueSave();
        };
        ApplyTexture();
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
    }

    private static Brush MakeGlossBrush()
    {
        // a diagonal sheen across the top-left, a soft shade at the bottom-right: the look of a glossy surface
        var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x5A, 0xFF, 0xFF, 0xFF), 0.00));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x1C, 0xFF, 0xFF, 0xFF), 0.36));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0xFF, 0xFF, 0xFF), 0.39));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x00, 0x00, 0x00, 0x00), 0.62));
        g.GradientStops.Add(new GradientStop(Color.FromArgb(0x26, 0x00, 0x00, 0x00), 1.00));
        g.Freeze();
        return g;
    }

    private static Brush MakeTileBrush(string kind)
    {
        var tile = MakeTextureTile(kind);
        var b = new ImageBrush(tile)
        {
            TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, tile.PixelWidth, tile.PixelHeight), Stretch = Stretch.Fill,
        };
        RenderOptions.SetBitmapScalingMode(b, BitmapScalingMode.NearestNeighbor);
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

    private static BitmapSource MakeTextureTile(string kind)
    {
        int w;
        byte[] px;
        switch (kind)
        {
            case "Grain":
            {
                // film grain: coarse specks, made at half size and doubled so each speck is 2x2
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
                // warm cream speckle plus short dark fibres lying in all directions
                var rnd = new Random(33);
                w = 256;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                        PutPixel(px, w, x, y, 238, (byte)(6 + rnd.Next(14)));
                for (int f = 0; f < 260; f++)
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
                // a flat, frosted veil with a very fine tooth
                var rnd = new Random(44);
                w = 128;
                px = new byte[w * w * 4];
                for (int y = 0; y < w; y++)
                    for (int x = 0; x < w; x++)
                        PutPixel(px, w, x, y, (byte)(140 + rnd.Next(-20, 21)), (byte)(22 + rnd.Next(16)));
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

using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Lemnis;

// Tabs lean a little toward the pointer, settle back with a soft springy bounce, and catch a light shine that follows the
// cursor (the same idea as the membership card). Cheap on purpose:
//  - only the tab under the pointer, plus tabs still settling, are touched;
//  - one CompositionTarget.Rendering hook that is attached only while something is moving (zero cost when idle);
//  - no extra bitmaps or effects, just a transform and a radial brush per tab that has been hovered.
// Switch off in Settings > Appearance > Tab bounce and shine, or when Windows animations are off.
public partial class MainWindow
{
    private sealed class TabFx
    {
        public ListBoxItem Item = null!;
        public FrameworkElement? Root;
        public Border? Sheen;
        public RadialGradientBrush? Brush;
        public readonly TranslateTransform Move = new();
        public readonly ScaleTransform Scale = new(1, 1);
        public readonly RotateTransform Tilt = new();
        public double X, Y, S = 1, R, VX, VY, VS, VR;   // where it is, and how fast it is moving
        public double TX, TY, TS = 1, TR;               // where it is heading
        public double Glow, TGlow;
        public bool Ready;
    }

    private readonly ConditionalWeakTable<ListBoxItem, TabFx> _tabFx = new();
    private readonly List<TabFx> _tabFxActive = new();
    private TabFx? _tabFxHover;
    private bool _tabFxHooked;
    private TimeSpan _tabFxLast;

    private void InitTabPhysics()
    {
        foreach (var list in new[] { TabList, TopTabList, IconTabList })
        {
            list.MouseMove += OnTabFxMove;
            list.MouseLeave += (_, _) => ReleaseTabFx();
            list.PreviewMouseLeftButtonDown += (_, _) => ReleaseTabFx();   // a press may start a drag: let go first
        }
    }

    private bool TabFxEnabled => _settings.TabPhysics && SystemParameters.ClientAreaAnimation;

    private void OnTabFxMove(object sender, MouseEventArgs e)
    {
        try
        {
            if (!TabFxEnabled) { ReleaseTabFx(); return; }
            if (e.LeftButton == MouseButtonState.Pressed) { ReleaseTabFx(); return; }
            if (sender is not ListBox lb || e.OriginalSource is not DependencyObject src) return;
            if (ItemsControl.ContainerFromElement(lb, src) is not ListBoxItem item) { ReleaseTabFx(); return; }

            var fx = _tabFx.GetValue(item, i => new TabFx { Item = i });
            if (!ReferenceEquals(fx, _tabFxHover))
            {
                ReleaseTabFx();
                if (!AttachTabFx(fx)) return;
                _tabFxHover = fx;
                fx.TS = 1.025;
                fx.TGlow = 1;
            }

            var p = e.GetPosition(item);
            double w = Math.Max(1, item.ActualWidth), h = Math.Max(1, item.ActualHeight);
            double nx = Math.Clamp((p.X - w / 2) / (w / 2), -1, 1);
            double ny = Math.Clamp((p.Y - h / 2) / (h / 2), -1, 1);
            fx.TX = nx * 3.0;     // leans toward the cursor, a few pixels
            fx.TY = ny * 1.2;
            fx.TR = nx * 0.7;     // and tips a hair, in degrees
            if (fx.Brush != null)
            {
                var c = new Point(Math.Clamp(p.X / w, 0, 1), Math.Clamp(p.Y / h, 0, 1));
                fx.Brush.Center = c;
                fx.Brush.GradientOrigin = c;
            }
            KickTabFx(fx);
        }
        catch { }
    }

    private bool AttachTabFx(TabFx fx)
    {
        if (fx.Ready) return true;
        fx.Item.ApplyTemplate();
        var root = fx.Item.Template?.FindName("Fx", fx.Item) as FrameworkElement;
        var sheen = fx.Item.Template?.FindName("Sheen", fx.Item) as Border;
        if (root == null || sheen == null) return false;

        byte a = _shellIsDark ? (byte)0x34 : (byte)0xA0;   // white shine; stronger on light themes so it still shows
        fx.Brush = new RadialGradientBrush { RadiusX = 0.8, RadiusY = 1.6 };
        fx.Brush.GradientStops.Add(new GradientStop(Color.FromArgb(a, 0xFF, 0xFF, 0xFF), 0.0));
        fx.Brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 0xFF, 0xFF, 0xFF), 1.0));
        sheen.Background = fx.Brush;

        var group = new TransformGroup();
        group.Children.Add(fx.Scale);
        group.Children.Add(fx.Tilt);
        group.Children.Add(fx.Move);
        root.RenderTransform = group;
        fx.Root = root;
        fx.Sheen = sheen;
        fx.Ready = true;
        return true;
    }

    private void ReleaseTabFx()
    {
        var fx = _tabFxHover;
        _tabFxHover = null;
        if (fx == null) return;
        fx.TX = fx.TY = fx.TR = 0;
        fx.TS = 1;
        fx.TGlow = 0;
        KickTabFx(fx);   // it springs back and overshoots a little on the way
    }

    private void KickTabFx(TabFx fx)
    {
        if (!_tabFxActive.Contains(fx)) _tabFxActive.Add(fx);
        if (_tabFxHooked) return;
        _tabFxHooked = true;
        _tabFxLast = TimeSpan.Zero;
        CompositionTarget.Rendering += OnTabFxFrame;
    }

    private static void Spring(ref double x, ref double v, double target, double k, double c, double dt)
    {
        v += (-k * (x - target) - c * v) * dt;   // semi-implicit Euler: stable at frame rates
        x += v * dt;
    }

    private void OnTabFxFrame(object? sender, EventArgs e)
    {
        double dt = 1.0 / 60;
        if (e is RenderingEventArgs re)
        {
            if (_tabFxLast != TimeSpan.Zero) dt = Math.Clamp((re.RenderingTime - _tabFxLast).TotalSeconds, 0.001, 1.0 / 30);
            if (re.RenderingTime == _tabFxLast) return;   // WPF can raise Rendering twice for one frame
            _tabFxLast = re.RenderingTime;
        }

        for (int i = _tabFxActive.Count - 1; i >= 0; i--)
        {
            var fx = _tabFxActive[i];
            if (!fx.Ready) { _tabFxActive.RemoveAt(i); continue; }

            // a little under-damped on purpose: that is the bounce
            Spring(ref fx.X, ref fx.VX, fx.TX, 300, 15, dt);
            Spring(ref fx.Y, ref fx.VY, fx.TY, 300, 15, dt);
            Spring(ref fx.R, ref fx.VR, fx.TR, 260, 13, dt);
            Spring(ref fx.S, ref fx.VS, fx.TS, 360, 15, dt);
            fx.Glow += (fx.TGlow - fx.Glow) * Math.Min(1, dt * 12);

            fx.Move.X = fx.X; fx.Move.Y = fx.Y;
            fx.Tilt.Angle = fx.R;
            fx.Scale.ScaleX = fx.Scale.ScaleY = fx.S;
            if (fx.Sheen != null) fx.Sheen.Opacity = Math.Clamp(fx.Glow, 0, 1);

            bool still = Math.Abs(fx.X - fx.TX) < 0.02 && Math.Abs(fx.Y - fx.TY) < 0.02 && Math.Abs(fx.R - fx.TR) < 0.02
                      && Math.Abs(fx.S - fx.TS) < 0.0005 && Math.Abs(fx.VX) + Math.Abs(fx.VY) + Math.Abs(fx.VR) + Math.Abs(fx.VS) < 0.05
                      && Math.Abs(fx.Glow - fx.TGlow) < 0.01;
            if (!still) continue;

            fx.X = fx.TX; fx.Y = fx.TY; fx.R = fx.TR; fx.S = fx.TS; fx.Glow = fx.TGlow;
            fx.VX = fx.VY = fx.VR = fx.VS = 0;
            fx.Move.X = fx.X; fx.Move.Y = fx.Y; fx.Tilt.Angle = fx.R;
            fx.Scale.ScaleX = fx.Scale.ScaleY = fx.S;
            if (fx.Sheen != null) fx.Sheen.Opacity = fx.Glow;
            _tabFxActive.RemoveAt(i);   // resting: no more work for this tab until the pointer moves again
        }

        if (_tabFxActive.Count == 0)
        {
            CompositionTarget.Rendering -= OnTabFxFrame;
            _tabFxHooked = false;
        }
    }
}

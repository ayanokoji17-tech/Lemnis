using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Lemnis;

// Two-finger back / forward, Chrome style. A round badge slides in from the edge while you swipe, its ring fills,
// it turns blue and pops when far enough, and the page changes when your fingers lift. Touchpad coasting is detected
// (events getting weaker) so the page changes at lift-off instead of after the whole coast. The state lives here, not
// in the page, so one gesture can never take more than one step. Swiping the other way before lifting cancels.
public partial class MainWindow
{
    private const double SwipeNavDistance = 210;   // page pixels of sideways movement needed; tuned for crisp one-flick feel
    private const double SwipeNavStepCap = 55;     // one event counts at most this much, so one wheel click cannot fill the badge
    private const int SwipeNavReleaseMs = 175;     // no movement for this long = fingers lifted
    private const int SwipeNavArmedReleaseMs = 85; // same, once the badge is full (the user is waiting)
    private const int SwipeNavQuietMs = 240;       // after a step, ignore remaining inertia until quiet this long

    private static readonly SolidColorBrush SwipeBlueBrush = CreateFrozenBrush(Color.FromRgb(0x1A, 0x73, 0xE8));
    private static readonly SolidColorBrush SwipeDarkDiscBrush = CreateFrozenBrush(Color.FromRgb(0x2D, 0x2F, 0x33));
    private static readonly SolidColorBrush SwipeLightDiscBrush = CreateFrozenBrush(Colors.White);
    private static readonly SolidColorBrush SwipeLightArrowBrush = CreateFrozenBrush(Color.FromRgb(0x4F, 0x53, 0x58));

    private static SolidColorBrush CreateFrozenBrush(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private double _swipeSum, _swipeLastAbs, _swipePeak;
    private int _swipePane, _swipeDecay;
    private bool _swipeLocked, _swipeWasArmed, _swipeFading;
    private DateTime _swipeAt = DateTime.MinValue;
    private DispatcherTimer? _swipeTimer, _swipeAnim;
    private double _swipeShown, _swipeTarget, _swipeFade = 1, _swipePop = 1;
    private bool _swipeBack;
    private Popup? _swipePopup;
    private Grid? _swipeBadge;
    private Ellipse? _swipeDisc, _swipeRing;
    private TextBlock? _swipeArrow;
    private ScaleTransform? _swipeScale;

    private static double SwipeDx(JsonElement root) =>
        root.TryGetProperty("dx", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;

    private static readonly string[] OwnSwipeNavHosts =
    {
        "youtube.com", "youtu.be", "instagram.com", "twitter.com", "x.com",
        "reddit.com", "tiktok.com", "open.spotify.com", "photos.google.com",
        "maps.google.com", "figma.com", "canva.com", "notion.so", "discord.com"
    };

    private static bool IsSiteWithOwnSwipeNav(string? url)
    {
        string host = UrlUtil.HostOf(url).ToLowerInvariant();
        if (host.Length == 0) return false;
        foreach (var h in OwnSwipeNavHosts)
            if (host == h || host.EndsWith("." + h, StringComparison.Ordinal)) return true;
        return false;
    }

    private void OnSwipeDelta(int pane, double dx)
    {
        if (!_settings.SwipeNavigation || AnyOverlayOpen()) return;
        var coreCheck = pane == 1 ? _active?.View?.CoreWebView2 : _paneViews[pane]?.CoreWebView2;
        if (coreCheck == null || IsSiteWithOwnSwipeNav(coreCheck.Source))
        {
            _swipeSum = 0;
            HideSwipeBubble();
            return;
        }
        var now = DateTime.UtcNow;
        double gap = (now - _swipeAt).TotalMilliseconds;
        _swipeAt = now;
        if (_swipeLocked)
        {
            if (gap < SwipeNavQuietMs) return;
            _swipeLocked = false;
        }
        if (gap > SwipeNavQuietMs || pane != _swipePane)
        {
            _swipeSum = 0; _swipePeak = 0; _swipeLastAbs = 0; _swipeDecay = 0; _swipeWasArmed = false;
        }
        _swipePane = pane;
        double clamped = Math.Clamp(dx, -SwipeNavStepCap, SwipeNavStepCap);
        double nextSum = _swipeSum + clamped;

        // Ignore tiny accidental jitter opposite the active swipe if that direction cannot navigate
        if (Math.Abs(_swipeSum) > 25 && Math.Sign(nextSum) != Math.Sign(_swipeSum))
        {
            bool canReverse = nextSum < 0 ? coreCheck.CanGoBack : coreCheck.CanGoForward;
            if (!canReverse) { _swipeSum = 0; HideSwipeBubble(); return; }
        }
        if (Math.Abs(nextSum) < 4) { _swipeSum = nextSum; HideSwipeBubble(); return; }
        if (nextSum < 0 ? !coreCheck.CanGoBack : !coreCheck.CanGoForward)
        {
            _swipeSum = 0;
            HideSwipeBubble();
            return;
        }
        _swipeSum = nextSum;

        // coasting: after the fingers lift the events keep coming but weaker and weaker
        double ad = Math.Abs(dx);
        _swipePeak = Math.Max(_swipePeak * 0.96, ad);
        _swipeDecay = ad < _swipeLastAbs && ad < _swipePeak * 0.72 ? _swipeDecay + 1 : 0;
        _swipeLastAbs = ad;

        ShowSwipeBubble(pane);
        bool armed = Math.Abs(_swipeSum) >= SwipeNavDistance;
        if (armed && _swipeDecay >= 2) { ReleaseSwipe(); return; }   // fingers are up: go now, do not wait for the coast to end

        _swipeTimer ??= NewSwipeTimer();
        _swipeTimer.Interval = TimeSpan.FromMilliseconds(armed ? SwipeNavArmedReleaseMs : SwipeNavReleaseMs);
        _swipeTimer.Stop();
        _swipeTimer.Start();
    }

    private DispatcherTimer NewSwipeTimer()
    {
        var t = new DispatcherTimer();
        t.Tick += (_, _) => ReleaseSwipe();
        return t;
    }

    private void ReleaseSwipe()
    {
        _swipeTimer?.Stop();
        double sum = _swipeSum;
        _swipeSum = 0; _swipePeak = 0; _swipeLastAbs = 0; _swipeDecay = 0;
        if (Math.Abs(sum) < SwipeNavDistance || AnyOverlayOpen()) { HideSwipeBubble(); return; }
        _swipeLocked = true;
        _swipeFading = true;   // the badge confirms with a short fade instead of vanishing
        StepHistory(_swipePane, sum < 0 ? -1 : 1);
    }

    private void HideSwipeBubble()
    {
        _swipeTarget = 0;
        if (_swipePopup?.IsOpen == true) StartSwipeAnim();
    }

    private void ShowSwipeBubble(int pane)
    {
        double progress = Math.Min(1, Math.Abs(_swipeSum) / SwipeNavDistance);
        if (progress < 0.08) { HideSwipeBubble(); return; }   // ignore small accidental drifts
        _swipeFading = false;
        _swipeFade = 1;
        _swipeBack = _swipeSum < 0;
        _swipeTarget = progress;

        if (_swipePopup == null)
        {
            _swipeDisc = new Ellipse { Width = 48, Height = 48 };
            _swipeRing = new Ellipse
            {
                Width = 48, Height = 48, StrokeThickness = 3, Stroke = new SolidColorBrush(Color.FromRgb(0x1A, 0x73, 0xE8)),
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform(-90)
            };
            _swipeArrow = new TextBlock { FontSize = 22, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -2, 0, 0) };
            _swipeScale = new ScaleTransform(1, 1);
            _swipeBadge = new Grid { Width = 48, Height = 48, Margin = new Thickness(10), IsHitTestVisible = false,
                RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _swipeScale,
                Effect = new DropShadowEffect { BlurRadius = 12, ShadowDepth = 2, Opacity = 0.3 } };
            _swipeBadge.Children.Add(_swipeDisc);
            _swipeBadge.Children.Add(_swipeRing);
            _swipeBadge.Children.Add(_swipeArrow);
            _swipePopup = new Popup { AllowsTransparency = true, Placement = PlacementMode.Relative, Child = _swipeBadge, IsHitTestVisible = false };
        }

        FrameworkElement host = pane == 1 ? PrimaryHost : PaneHostFor(pane);
        _swipePopup.PlacementTarget = host;
        _swipePopup.VerticalOffset = Math.Max(0, host.ActualHeight / 2 - 34);
        _swipeArrow!.Text = _swipeBack ? "\u2190" : "\u2192";
        StartSwipeAnim();
    }

    private void StartSwipeAnim()
    {
        if (_swipePopup == null) return;
        if (_swipeAnim == null)
        {
            _swipeAnim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _swipeAnim.Tick += (_, _) => SwipeAnimTick();
        }
        _swipePopup.IsOpen = true;
        if (!_swipeAnim.IsEnabled) _swipeAnim.Start();
    }

    // eases the badge toward the finger's position every frame, so it glides in, follows, and retracts smoothly
    private void SwipeAnimTick()
    {
        var pop = _swipePopup;
        if (pop == null || pop.PlacementTarget is not FrameworkElement host) { _swipeAnim?.Stop(); return; }
        bool committing = _swipeFading;
        _swipeShown += (_swipeTarget - _swipeShown) * 0.35;
        if (committing) _swipeFade = Math.Max(0, _swipeFade - 0.09);
        if ((committing && _swipeFade <= 0) || (!committing && _swipeTarget == 0 && _swipeShown < 0.01))
        {
            _swipeAnim!.Stop();
            pop.IsOpen = false;
            _swipeShown = 0; _swipeFade = 1; _swipeFading = false; _swipeWasArmed = false;
            return;
        }

        double p = _swipeShown, eased = 1 - Math.Pow(1 - p, 2.2);
        bool ready = _swipeTarget >= 1;
        pop.HorizontalOffset = _swipeBack ? -44 + 62 * eased : Math.Max(0, host.ActualWidth - 24 - 62 * eased);
        pop.Opacity = (committing ? _swipeFade : 1) * Math.Min(1, p * 4);

        bool dark = Application.Current.TryFindResource("SurfaceBrush") is SolidColorBrush sb && sb.Color.R + sb.Color.G + sb.Color.B < 384;
        _swipeDisc!.Fill = ready ? SwipeBlueBrush : dark ? SwipeDarkDiscBrush : SwipeLightDiscBrush;
        _swipeArrow!.Foreground = ready || dark ? Brushes.White : SwipeLightArrowBrush;
        _swipeRing!.Opacity = ready ? 0 : 1;
        // dash lengths are in multiples of the stroke thickness; the ring's centre line is 45 px across
        _swipeRing.StrokeDashArray = new DoubleCollection { Math.Min(1, p) * Math.PI * 45 / 3, 100 };

        // a small pop the moment the badge fills, then a settle
        if (ready && !_swipeWasArmed) _swipePop = 1.18;
        _swipeWasArmed = ready;
        _swipePop += (1 - _swipePop) * 0.25;
        double s = (committing ? 1 + (1 - _swipeFade) * 0.15 : 1) * (0.82 + 0.18 * Math.Min(1, p * 1.5)) * _swipePop;
        _swipeScale!.ScaleX = _swipeScale.ScaleY = s;
    }
}

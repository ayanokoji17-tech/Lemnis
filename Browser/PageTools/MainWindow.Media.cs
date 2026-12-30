using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Lemnis;

// Sidebar media controller extras (the card itself lives in MainWindow.xaml + MainWindow.MediaController.cs):
//  - it is shown only while the playing tab is NOT the one on screen (UpdateMediaControllerUi),
//  - a tiny 5-bar audio visualizer sits in its title row.
//
// Where the bars come from: while the card is visible, a small script is injected into the media tab (MediaVizScript). It reads the
// page's own <video>/<audio> through captureStream() + an AnalyserNode that is wired to a silent gain, so it never changes what you
// hear. It posts 5 levels about 14x a second. If the page's audio cannot be read (DRM / cross-origin media, no audio track, suspended
// AudioContext) or the page stops answering, the bars fall back to a gentle simulated pattern, driven by the real play/pause/mute state.
// Nothing runs while the card is hidden: the script is stopped and the timer is off.
public partial class MainWindow
{
    private const int VizBars = 5;
    private const int DispBars = 15;            // drawn bars; the page sends 5 levels, the rest is interpolated
    private readonly ScaleTransform[] _vizScale = new ScaleTransform[DispBars];
    private readonly double[] _vizTarget = new double[VizBars];
    private readonly double[] _vizLevel = new double[DispBars];
    private DispatcherTimer? _vizTimer;
    private BrowserTab? _vizTab;                 // the tab the script is currently running in
    private DateTime _vizLastFrame = DateTime.MinValue;
    private bool _vizSim;                        // page cannot give a readable signal: show the simulated pattern
    private DateTime _mediaGraceUntil = DateTime.MinValue;
    private DispatcherTimer? _mediaGraceTimer;

    private const string MediaVizScript = """
(function () {
  if (window.__qbViz) { window.__qbViz.start(); return; }
  var Q = window.__qbViz = { timer: 0, ctx: null, recs: new WeakMap(), bad: new WeakMap(), quiet: 0, last: '' };
  function post(o) { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) {} }

  function pick() {
    var list = document.querySelectorAll('video, audio'), best = null;
    for (var i = 0; i < list.length; i++) {
      var m = list[i];
      if (m.paused || m.ended || m.readyState < 2) continue;
      if (!best || (best.muted && !m.muted)) best = m;
    }
    return best;
  }

  function hook(m) {
    var rec = Q.recs.get(m);
    if (rec && rec.track.readyState === 'live') return rec;
    if (rec) { try { rec.src.disconnect(); } catch (e) {} Q.recs.delete(m); }
    var t0 = Q.bad.get(m);
    if (t0 && Date.now() - t0 < 3000) return null;
    try {
      if (!m.captureStream) throw 0;
      var stream = m.captureStream();
      stream.getVideoTracks().forEach(function (v) { try { v.stop(); } catch (e) {} });
      var tracks = stream.getAudioTracks();
      if (!tracks.length) throw 0;
      if (!Q.ctx) {
        var AC = window.AudioContext || window.webkitAudioContext;
        if (!AC) throw 0;
        Q.ctx = new AC();
      }
      var an = Q.ctx.createAnalyser();
      an.fftSize = 256;
      an.smoothingTimeConstant = 0.55;
      var src = Q.ctx.createMediaStreamSource(new MediaStream([tracks[0]]));
      var silent = Q.ctx.createGain();
      silent.gain.value = 0;
      src.connect(an); an.connect(silent); silent.connect(Q.ctx.destination);
      rec = { an: an, src: src, track: tracks[0], buf: new Uint8Array(an.frequencyBinCount) };
      Q.recs.set(m, rec);
      return rec;
    } catch (e) {
      Q.bad.set(m, Date.now());
      return null;
    }
  }

  var EDGES = [0, 3, 7, 15, 31, 61];
  function tick() {
    var m = pick();
    var out = { type: 'viz', on: !!m, m: 'live', b: [0, 0, 0, 0, 0] };
    if (m) {
      var rec = hook(m);
      if (!rec) {
        out.m = 'sim';
      } else {
        if (Q.ctx.state === 'suspended') { try { Q.ctx.resume(); } catch (e) {} }
        var d = rec.buf, sum = 0;
        rec.an.getByteFrequencyData(d);
        for (var k = 0; k < 5; k++) {
          var a = 0, n = EDGES[k + 1] - EDGES[k];
          for (var j = EDGES[k]; j < EDGES[k + 1]; j++) a += d[j];
          var v = Math.min(1, Math.pow(a / n / 255, 0.85) * 1.45);
          out.b[k] = Math.round(v * 100) / 100;
          sum += v;
        }
        if (sum < 0.02) Q.quiet++; else Q.quiet = 0;
        if (Q.quiet > 90) out.m = 'sim';
      }
    }
    var key = out.on + out.m + out.b.join(',');
    if (!out.on && Q.last === key) return;
    Q.last = key;
    post(out);
  }

  Q.start = function () {
    if (Q.timer) return;
    Q.quiet = 0; Q.last = '';
    if (Q.ctx && Q.ctx.state === 'suspended') { try { Q.ctx.resume(); } catch (e) {} }
    Q.timer = setInterval(tick, 70);
    tick();
  };
  Q.stop = function () {
    if (Q.timer) { clearInterval(Q.timer); Q.timer = 0; }
    if (Q.ctx && Q.ctx.state === 'running') { try { Q.ctx.suspend(); } catch (e) {} }
  };
  Q.start();
})();
""";

    private void BuildMediaVisualizer()
    {
        // Slim strip across the top of the card. UniformGrid cells share the card width, so the equalizer is always
        // exactly as wide as the sidebar. Bars use the sidebar's own text colour (theme resource, follows theme changes).
        for (int i = 0; i < DispBars; i++)
        {
            var scale = new ScaleTransform(1, 0.12);
            var bar = new Border
            {
                Margin = new Thickness(1.2, 0, 1.2, 0),
                CornerRadius = new CornerRadius(1.5),
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Height = 16,
                Opacity = 0.78,
                RenderTransformOrigin = new Point(0.5, 1),
                RenderTransform = scale
            };
            bar.SetResourceReference(Border.BackgroundProperty, "TextBrush");
            _vizScale[i] = scale;
            MediaVizHost.Children.Add(bar);
        }
    }

    /// <summary>Starts/stops the page script and the bar animation to match whether the card is on screen.</summary>
    private void SyncMediaVisualizer(bool show)
    {
        show = false;   // the equalizer was replaced by the dynamic island: nothing is injected into pages and no timer runs
        var want = show ? _mediaTab : null;

        if (_vizTab != null && _vizTab != want)
        {
            var old = _vizTab;
            _vizTab = null;
            _ = RunVizScriptAsync(old, "window.__qbViz && window.__qbViz.stop();");
        }
        if (want != null && _vizTab != want)
        {
            _vizTab = want;
            _vizLastFrame = DateTime.MinValue;
            _ = RunVizScriptAsync(want, MediaVizScript);
        }

        if (want != null) EnsureVizTimer();
        else _vizTimer?.Stop();
    }

    private static async Task RunVizScriptAsync(BrowserTab tab, string js)
    {
        try
        {
            var core = tab.View.CoreWebView2;
            if (core != null) await core.ExecuteScriptAsync(js);
        }
        catch
        {
            // tab closed or unloaded: the bars fall back to the simulated pattern
        }
    }

    private void EnsureVizTimer()
    {
        _vizTimer ??= CreateVizTimer();
        if (!_vizTimer.IsEnabled) _vizTimer.Start();
    }

    private DispatcherTimer CreateVizTimer()
    {
        var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(40) };
        timer.Tick += (_, _) => OnVizTick();
        return timer;
    }

    private void OnVizFrame(JsonElement root)
    {
        _vizLastFrame = DateTime.UtcNow;
        bool on = !(root.TryGetProperty("on", out var o) && o.ValueKind == JsonValueKind.False);
        // "sim": page says the signal is unreadable; "not on" while the host still hears audio: it comes from somewhere the script cannot see (an iframe)
        _vizSim = Prop(root, "m") == "sim" || !on;
        if (root.TryGetProperty("b", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var v in arr.EnumerateArray())
            {
                if (i >= VizBars) break;
                _vizTarget[i++] = v.ValueKind == JsonValueKind.Number ? Math.Clamp(v.GetDouble(), 0.0, 1.0) : 0.0;
            }
        }
        EnsureVizTimer();
    }

    private void OnVizTick()
    {
        var tab = _mediaTab;
        bool playing = tab != null && tab.IsPlayingAudio && !_mediaPausedByUser;
        bool muted = tab != null && tab.IsMuted;
        bool fresh = (DateTime.UtcNow - _vizLastFrame).TotalMilliseconds < 1500;
        double t = Environment.TickCount64 / 1000.0;
        double settled = 0;

        for (int i = 0; i < DispBars; i++)
        {
            double desired = 0;
            if (playing && !muted)
            {
                if (fresh && !_vizSim)
                {
                    // spread the 5 measured levels over the drawn bars
                    double pos = i * (VizBars - 1) / (double)(DispBars - 1);
                    int lo = (int)Math.Floor(pos), hi = Math.Min(VizBars - 1, lo + 1);
                    desired = _vizTarget[lo] + (_vizTarget[hi] - _vizTarget[lo]) * (pos - lo);
                }
                else
                {
                    desired = Math.Min(1.0, 0.30 + 0.42 * Math.Abs(Math.Sin(t * (2.3 + 0.37 * (i % 7)) + i * 1.7)) + 0.18 * Math.Abs(Math.Sin(t * (5.1 - 0.25 * (i % 9)) + i)));
                }
            }
            double k = desired > _vizLevel[i] ? 0.5 : 0.16;   // quick attack, slower release
            _vizLevel[i] += (desired - _vizLevel[i]) * k;
            _vizScale[i].ScaleY = 0.12 + 0.88 * Math.Clamp(_vizLevel[i], 0.0, 1.0);
            settled += _vizLevel[i];
        }

        // nothing playing and the bars are back at rest: stop ticking
        if (!playing && settled < 0.02 * DispBars / VizBars) _vizTimer?.Stop();
    }

    /// <summary>Keep the card for a few seconds when audio stops by itself (track change, ad break) so it does not flicker away.</summary>
    private void StartMediaGrace()
    {
        _mediaGraceUntil = DateTime.UtcNow.AddSeconds(6);
        _mediaGraceTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(6.2) };
        _mediaGraceTimer.Stop();
        _mediaGraceTimer.Tick -= OnMediaGraceTick;
        _mediaGraceTimer.Tick += OnMediaGraceTick;
        _mediaGraceTimer.Start();
    }

    private void OnMediaGraceTick(object? sender, EventArgs e)
    {
        _mediaGraceTimer?.Stop();
        UpdateMediaControllerUi();
    }
}

using System.Speech.Synthesis;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Read aloud (0.14.45): page menu "Read aloud" and >read / >speak read the selected text, or the page's main text,
// with the Windows voices (System.Speech = SAPI, NuGet System.Speech 8.0.0; works offline). A small window at the
// bottom right has Pause/Resume and Stop. The synthesizer is created on first use and disposed on Stop (low RAM).
public partial class MainWindow
{
    private SpeechSynthesizer? _speech;
    private Window? _speechBar;

    private const string ReadAloudScript = @"(() => {
  const sel = (window.getSelection() || '').toString().trim();
  if (sel.length > 0) return sel;
  const main = document.querySelector('article') || document.querySelector('main') || document.body;
  return main ? (main.innerText || '').slice(0, 100000) : '';
})()";

    private async Task ReadAloudAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) { ShowToast("Open a page first"); return; }
        string text = "";
        try { text = JsonSerializer.Deserialize<string>(await core.ExecuteScriptAsync(ReadAloudScript)) ?? ""; } catch { }
        text = text.Trim();
        if (text.Length == 0) { ShowToast("Nothing to read on this page"); return; }

        StopReadAloud();
        try
        {
            _speech = new SpeechSynthesizer();
            _speech.SetOutputToDefaultAudioDevice();
            _speech.SpeakCompleted += (_, _) => Dispatcher.BeginInvoke(new Action(StopReadAloud));
            _speech.SpeakAsync(text);
        }
        catch
        {
            StopReadAloud();
            ShowToast("Windows speech is not available on this PC");
            return;
        }
        ShowSpeechBar();
    }

    private void ShowSpeechBar()
    {
        var (bg, fg, _, _) = DialogColors();
        var pause = MakeDialogButton("Pause");
        var stop = MakeDialogButton("Stop");
        pause.Margin = new Thickness(0, 0, 8, 0);
        pause.MinWidth = 90;
        stop.MinWidth = 90;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        row.Children.Add(new TextBlock { Text = "🔊 Reading aloud", Foreground = fg, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0), FontFamily = new System.Windows.Media.FontFamily("Segoe UI Emoji, Segoe UI") });
        row.Children.Add(pause);
        row.Children.Add(stop);
        var win = new Window { Owner = this, Content = row, Background = bg, WindowStyle = WindowStyle.ToolWindow, Title = "Read aloud",
            SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false };
        pause.Click += (_, _) =>
        {
            if (_speech is null) return;
            try
            {
                if (_speech.State == SynthesizerState.Paused) { _speech.Resume(); pause.Content = "Pause"; }
                else { _speech.Pause(); pause.Content = "Resume"; }
            }
            catch { }
        };
        stop.Click += (_, _) => StopReadAloud();
        win.Closed += (_, _) => { if (ReferenceEquals(_speechBar, win)) { _speechBar = null; StopReadAloud(); } };
        win.Loaded += (_, _) =>
        {
            win.Left = Left + ActualWidth - win.ActualWidth - 24;
            win.Top = Top + ActualHeight - win.ActualHeight - 24;
        };
        _speechBar = win;
        win.Show();
    }

    private void StopReadAloud()
    {
        var s = _speech;
        _speech = null;
        if (s != null)
        {
            try { s.SpeakAsyncCancelAll(); } catch { }
            try { s.Dispose(); } catch { }
        }
        var bar = _speechBar;
        _speechBar = null;
        try { bar?.Close(); } catch { }
    }
}

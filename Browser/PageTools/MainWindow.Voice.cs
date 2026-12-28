using System.Speech.Recognition;
using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Voice search (0.14.86, queue 5 item 61). Page menu "Voice search", >voice / >listen, Alt+V, and an optional microphone
// button after the Home button (Settings > General > "Show microphone button", default off). It listens once through the
// default microphone with Windows speech recognition (System.Speech.Recognition = SAPI, NuGet System.Speech 8.0.0, offline,
// needs a Windows speech recognizer language installed) and then searches for / opens what was said in the CURRENT tab
// (same rules as typing it in the address bar, so a spoken search phrase uses the default search engine). The engine is
// created per use and disposed afterwards (low RAM). Nothing is recorded or stored; only the recognized text is used.
public partial class MainWindow
{
    private SpeechRecognitionEngine? _voice;
    private Button? _micButton;
    private string _voiceHeard = "";

    private void StopVoiceSearch(bool cancel)
    {
        var v = _voice;
        _voice = null;
        if (v == null) return;
        try { if (cancel) v.RecognizeAsyncCancel(); } catch { }
        try { v.Dispose(); } catch { }
        if (_micButton != null) _micButton.Opacity = 1;
    }

    private void ToggleVoiceSearch()
    {
        if (_voice != null) { StopVoiceSearch(true); ShowToast("Voice search stopped"); return; }
        try
        {
            _voiceHeard = "";
            var engine = new SpeechRecognitionEngine();
            engine.InitialSilenceTimeout = TimeSpan.FromSeconds(6);
            engine.BabbleTimeout = TimeSpan.FromSeconds(8);
            engine.EndSilenceTimeout = TimeSpan.FromSeconds(1);
            engine.LoadGrammar(new DictationGrammar());
            engine.SetInputToDefaultAudioDevice();
            engine.SpeechRecognized += (_, e) =>
            {
                string t = e.Result.Text?.Trim() ?? "";
                if (t.Length > 0) _voiceHeard = t;
            };
            engine.RecognizeCompleted += (_, _) => Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!ReferenceEquals(_voice, engine)) return;   // stopped by hand already
                StopVoiceSearch(false);
                string heard = _voiceHeard;
                _voiceHeard = "";
                if (heard.Length == 0) { ShowToast("Did not hear anything"); return; }
                ShowToast("Heard: " + heard);
                CloseOverlays();
                _ = NavigateActiveAsync(heard);
            }));
            _voice = engine;
            if (_micButton != null) _micButton.Opacity = 0.55;
            ShowToast("Listening… say what to search for", null, "Undo", 6);
            engine.RecognizeAsync(RecognizeMode.Single);
        }
        catch
        {
            StopVoiceSearch(false);
            ShowToast("No microphone or Windows speech recognition is not available on this PC");
        }
    }

    private void UpdateMicButton()
    {
        if (!_settings.ShowVoiceButton)
        {
            if (_micButton != null) _micButton.Visibility = Visibility.Collapsed;
            return;
        }
        if (_micButton == null)
        {
            _micButton = new Button { Content = "\uE720", FontFamily = SiteIconFont, Focusable = false, ToolTip = "Voice search (Alt+V)" };
            if (TryFindResource("GhostButton") is Style st) _micButton.Style = st;
            System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(_micButton, true);
            _micButton.Click += (_, _) => ToggleVoiceSearch();
            int at = _homeButton != null ? TopNavArrows.Children.IndexOf(_homeButton) : TopNavArrows.Children.IndexOf(ReloadButton);
            TopNavArrows.Children.Insert(at >= 0 ? at + 1 : TopNavArrows.Children.Count, _micButton);
        }
        _micButton.Visibility = Visibility.Visible;
    }

    partial void AddMoreSettingsRowsLater22()
    {
        AddRow("General", "voice", "Voice search", "\uE720", "\uE720",
            "Show microphone button", "Adds a microphone button for voice search (also Alt+V and >voice). Uses Windows speech recognition, nothing is recorded",
            SettingCheck(_settings.ShowVoiceButton, v => { _settings.ShowVoiceButton = v; UpdateMicButton(); }),
            extraWords: "voice search microphone speak listen dictation speech");
        AddMoreSettingsRowsLater23();
    }

    partial void AddMoreSettingsRowsLater23();
}

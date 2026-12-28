using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Lemnis;

// Copied-links history (0.14.108, queue 7 item 86). Settings > Privacy > "Remember links I copy" (default OFF, because it watches the
// clipboard). While on, every clipboard text that is a single http(s) address (max 2000 characters) is added to a list kept ONLY IN
// MEMORY (newest first, 30 entries, never written to disk, gone when the browser closes). >clips / >links / page menu "Copied links…"
// lists them: Enter opens in the current tab, Ctrl+Enter in a new tab, Delete forgets one. Uses AddClipboardFormatListener + WM_CLIPBOARDUPDATE, handled in
// WndProcHook (MainWindow.Swipe.cs). Text copied from password fields is not special-cased: that is why it is off by default.
public partial class MainWindow
{
    private const int WM_CLIPBOARDUPDATE = 0x031D;
    [DllImport("user32.dll", SetLastError = true)] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

    private readonly List<(string Url, DateTime At)> _copiedLinks = new();
    private bool _clipListening;

    private void UpdateClipboardListener()
    {
        try
        {
            IntPtr h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero) return;
            if (_settings.LinkClipboard && !_clipListening) _clipListening = AddClipboardFormatListener(h);
            else if (!_settings.LinkClipboard && _clipListening) { RemoveClipboardFormatListener(h); _clipListening = false; _copiedLinks.Clear(); }
        }
        catch { }
    }

    private void OnClipboardUpdate()
    {
        if (!_settings.LinkClipboard) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            string text = "";
            for (int i = 0; i < 3 && text.Length == 0; i++)
            {
                try { if (System.Windows.Clipboard.ContainsText()) text = (System.Windows.Clipboard.GetText() ?? "").Trim(); break; }
                catch { System.Threading.Thread.Sleep(30); }   // the clipboard can be locked for a moment by the app that wrote it
            }
            if (text.Length == 0 || text.Length > 2000 || text.Contains('\n') || text.Contains(' ')) return;
            if (!text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !text.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            _copiedLinks.RemoveAll(c => c.Url == text);
            _copiedLinks.Insert(0, (text, DateTime.Now));
            if (_copiedLinks.Count > 30) _copiedLinks.RemoveRange(30, _copiedLinks.Count - 30);
        }));
    }

    private void OpenCopiedLinks()
    {
        if (!_settings.LinkClipboard) { ShowToast("Turn on Settings > Privacy > Remember links I copy first"); return; }
        if (_copiedLinks.Count == 0) { ShowToast("No copied links yet"); return; }
        ShowListPanel("Copied links", "Enter opens · Ctrl+Enter new tab · Delete forgets (kept in memory only)",
            q => _copiedLinks.Where(c => WordsMatch(q, c.Url)).Select(c => new PanelItem { Title = c.Url, Subtitle = c.At.ToString("T"), Tag = c.Url }).ToList(),
            (it, newTab) => { if (it.Tag is string u) OpenUrlFromPanel(u, newTab); },
            it => { if (it.Tag is string u) _copiedLinks.RemoveAll(c => c.Url == u); });
    }
}

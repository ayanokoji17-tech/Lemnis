using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

// Multiple windows (0.14.47, tabs + history + pop-up blocker in 0.14.74). Ctrl+N (and >newwindow, page menu "New window")
// opens an extra browser window that starts on a small custom start page (a search box, never a search site). Dragging a
// tab out of the main window and letting go outside it moves that page into its own window (private tabs stay put).
// An extra window is lighter than the main one: a thin tab strip (click to select, x to close, + for a new tab), back /
// forward / reload / address bar, "Move to main window" (⤒) to turn the current tab into a main-window tab. Links that
// open a new tab or window land as a tab in the SAME extra window; clicks only (script pop-ups follow the main window's
// "Block pop-ups" switch and "Always allow" list). Visited pages are recorded in the shared history (extra windows are
// never private). Extra windows are full MainWindow copies; closing one remembers its non-private tabs so "Reopen closed
// window" (>reopenwindow, page menu, command palette) restores it even after a restart.
public partial class MainWindow
{
    /// <summary>Remembers non-private tabs of a closed browser window (up to 10, persisted across restarts).</summary>
    private void NoteClosedWindow(List<string> urls)
    {
        if (RunFlags.IsGuest || urls.Count == 0) return;
        _settings.ClosedWindows.RemoveAll(w => w.Urls.SequenceEqual(urls));
        _settings.ClosedWindows.Add(new ClosedWindowEntry { Urls = urls.ToList(), ClosedAt = DateTime.Now });
        while (_settings.ClosedWindows.Count > 10) _settings.ClosedWindows.RemoveAt(0);
    }

    /// <summary>Reopens the last closed window with all its non-private tabs (>reopenwindow, page menu, command palette).</summary>
    private void ReopenClosedWindow()
    {
        if (_settings.ClosedWindows.Count == 0) { ShowToast("No closed window to reopen"); return; }
        var urls = _settings.ClosedWindows[^1].Urls.Where(u => !string.IsNullOrWhiteSpace(u)).ToList();
        _settings.ClosedWindows.RemoveAt(_settings.ClosedWindows.Count - 1);
        QueueSave();
        if (urls.Count == 0) { ShowToast("That window has no pages to reopen"); return; }
        OpenNewWindow(urls[0], urls.Skip(1).ToList());
    }

    private void OpenClosedWindowsPanel()
    {
        ShowListPanel("Recently closed windows", "Windows you closed (non-private tabs) · Enter reopens all of them in a new window",
            q => _settings.ClosedWindows.AsEnumerable().Reverse()
                .Where(w => w.Urls.Count > 0)
                .Where(w => q.Length == 0 || w.Urls.Any(u => u.Contains(q, StringComparison.OrdinalIgnoreCase)))
                .Select(w => new PanelItem
                {
                    Title = $"{w.Urls.Count} tab{(w.Urls.Count == 1 ? "" : "s")} · closed {w.ClosedAt:g}",
                    Subtitle = string.Join("  |  ", w.Urls.Take(3)),
                    Tag = w,
                }).ToList(),
            (it, _) =>
            {
                if (it.Tag is not ClosedWindowEntry entry || entry.Urls.Count == 0) return;
                _settings.ClosedWindows.Remove(entry);
                QueueSave();
                OpenNewWindow(entry.Urls[0], entry.Urls.Skip(1).ToList());
            },
            it =>
            {
                if (it.Tag is ClosedWindowEntry entry) { _settings.ClosedWindows.Remove(entry); QueueSave(); }
            });
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINTW { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINTW p);

    private bool CursorOutsideWindow()
    {
        try
        {
            if (!GetCursorPos(out var p)) return false;
            Point a = PointToScreen(new Point(0, 0)), b = PointToScreen(new Point(ActualWidth, ActualHeight));
            return p.X < a.X || p.Y < a.Y || p.X > b.X || p.Y > b.Y;
        }
        catch { return false; }
    }

    /// <summary>Ctrl+N, "New window", a dragged-out tab: opens a full copy of the launch window (sidebar, Spaces, new tab page) with one tab.</summary>
    private void OpenNewWindow(string? url = null, List<string>? moreUrls = null, Point? atScreenDip = null)
    {
        try
        {
            var win = new MainWindow(this, url, _current?.Name, atScreenDip);
            if (moreUrls != null) foreach (var u in moreUrls) win._pendingExternal.Add(u);
            win.Show();
            win.Activate();
        }
        catch (Exception ex)
        {
            ShowToast("Could not open a new window: " + ex.Message);
        }
    }

    private Point? CursorDip()
    {
        try
        {
            if (!GetCursorPos(out var p)) return null;
            var m = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
            return m is System.Windows.Media.Matrix mx ? new Point(p.X * mx.M11, p.Y * mx.M22) : new Point(p.X, p.Y);
        }
        catch { return null; }
    }

    private async Task PopOutTabAsync(BrowserTab tab)
    {
        if (tab.IsPrivate) { ShowToast("Private tabs cannot move to another window"); return; }
        string url = tab.Url ?? "";
        var at = CursorDip();
        if (UrlUtil.HostOf(url).Length == 0) { OpenNewWindow(null, null, at); return; }
        OpenNewWindow(url, null, at);
        try { await CloseTabAsync(tab); } catch { }
    }

    /// <summary>Called after a tab is dragged from this window and dropped into another window's tab bar.</summary>
    internal async Task RemoveTabAfterMoveOutAsync(BrowserTab tab)
    {
        int totalTabs = _spaces.Sum(s => s.Tabs.Count);
        if (totalTabs <= 1 && AllWindows.Count > 1)
        {
            Close();
            return;
        }
        try { await CloseTabAsync(tab); } catch { }
    }
}

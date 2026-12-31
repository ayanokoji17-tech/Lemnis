using System.Windows.Media;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

public partial class MainWindow
{
        // ---------------------------------------------------------------- pins & shortcuts

    private static bool SameSite(string a, string b)
    {
        string ha = UrlUtil.HostOf(a);
        return ha.Length > 0 && ha == UrlUtil.HostOf(b);
    }

    private async void PinRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PinnedSite pin) return;
        if (pin.LiveTab != null)
            await CloseTabAsync(pin.LiveTab);
        _pins.Remove(pin);
        SyncPinsToCurrentSpace();
        SaveNow();
    }

    private async void PinUnload_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PinnedSite pin && pin.LiveTab != null)
            await CloseTabAsync(pin.LiveTab);
    }

    private async void PinUnpinToTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PinnedSite pin)
            await UnpinSiteToRegularTabAsync(pin);
    }

    private async void TabContextPin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t)
            await PinTabAsync(t);
    }

    private async void TabContextDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t && !string.IsNullOrWhiteSpace(t.Url))
            await AddTabAsync(t.Url);
    }

    private async void TabContextClose_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t)
            await CloseTabAsync(t);
    }

    private async Task PinTabAsync(BrowserTab tab)
    {
        if (UrlUtil.HostOf(tab.Url).Length == 0) return;

        var already = _pins.FirstOrDefault(p => p.LiveTab == tab);
        if (already != null)
        {
            await UnpinSiteToRegularTabAsync(already);
            return;
        }

        var space = _spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (space != null)
        {
            _syncingSelection = true;
            space.Tabs.Remove(tab);
            _syncingSelection = false;
        }

        var pin = new PinnedSite
        {
            Url = tab.Url,
            Title = string.IsNullOrWhiteSpace(tab.Title) ? UrlUtil.HostOf(tab.Url) : tab.Title,
            Icon = tab.Icon,
            LiveTab = tab,
            IsActive = (tab == _active)
        };
        if (pin.Icon is null) pin.LoadIcon();
        _pins.Add(pin);
        SyncPinsToCurrentSpace();

        if (tab == _active)
        {
            _syncingSelection = true;
            TabList.SelectedItem = null;
            TopTabList.SelectedItem = null;
            IconTabList.SelectedItem = null;
            _syncingSelection = false;
        }

        ShowToast("Pinned " + UrlUtil.HostOf(tab.Url));
        SaveNow();
    }

    private async Task UnpinSiteToRegularTabAsync(PinnedSite pin)
    {
        _pins.Remove(pin);
        SyncPinsToCurrentSpace();
        var space = _current ?? _spaces[0];
        if (pin.LiveTab != null)
        {
            var tab = pin.LiveTab;
            pin.LiveTab = null;
            pin.IsActive = false;
            space.Tabs.Add(tab);
            await ActivateTabAsync(tab);
        }
        else if (!string.IsNullOrWhiteSpace(pin.Url))
        {
            await AddTabAsync(pin.Url, space.Name, true);
        }
        ShowToast("Unpinned " + UrlUtil.HostOf(pin.Url));
        SaveNow();
    }

    private void TogglePin()
    {
        if (_active is null || UrlUtil.HostOf(_active.Url).Length == 0) return;
        _ = PinTabAsync(_active);
    }

    /// <summary>Handles a Ctrl-shortcut. Key is a lowercase letter or digit; returns true when handled.</summary>
    private bool HandleShortcut(string key, bool shift)
    {
        if (key == "cleardata") { Dispatcher.BeginInvoke(OpenClearDataDialog); return true; }
        if (!RemapShortcut(ref key, ref shift)) return false;   // MainWindow.Shortcuts.cs
        string id = (shift ? "S+" : "") + key;

        // The same shortcut can arrive from both WPF and the injected page script; ignore the duplicate.
        var now = DateTime.UtcNow;
        bool duplicate = id == _lastShortcutKey && (now - _lastShortcutTime).TotalMilliseconds < 200;
        _lastShortcutKey = id;
        _lastShortcutTime = now;

        if (_settings.CustomUrlShortcuts.TryGetValue(id, out var customUrl))
        {
            if (!duplicate && NormalizeShortcutUrl(customUrl) is string validUrl)
            {
                CloseOverlays();
                _ = AddTabAsync(validUrl, _current?.Name, true, _active?.IsPrivate ?? false);
            }
            return true;
        }

        switch (id)
        {
            case "l":
                if (duplicate) return true;
                CloseOverlays();
                if (!_settings.VerticalTabs)
                {
                    HorizontalAddressBox.Focus();
                    HorizontalAddressBox.SelectAll();
                }
                else if (_settings.SidebarVisible && _settings.WideSidebar)
                {
                    ShowAddressPill();
                    AddressBox.Focus();
                    AddressBox.SelectAll();
                }
                else if (CompactAddressHost.Visibility == Visibility.Visible)
                {
                    CompactAddressBox.Focus();
                    CompactAddressBox.SelectAll();
                }
                else
                {
                    if (!_settings.SidebarVisible) ToggleSidebar();
                    if (!_settings.WideSidebar) { _settings.WideSidebar = true; ApplyLayoutState(); QueueSave(); }
                    FocusLater(AddressBox);
                }
                return true;
            case "fullscreen":
                if (!duplicate) ToggleWindowFullscreen();
                return true;
            case "t":
                if (!duplicate) _ = NewTabAsync();
                return true;
            case "S+t":
                if (!duplicate) _ = ReopenLastClosedTabAsync();
                return true;
            case "w":
                if (!duplicate && _active != null) _ = CloseTabAsync(_active);
                return true;
            case "s":
                if (!duplicate) ToggleSidebar();
                return true;
            case "d":
                if (!duplicate) TogglePin();
                return true;
            case "r":
                if (!duplicate) ReloadActive();
                return true;
            case "h":
                if (!duplicate) OpenHistoryTab();
                return true;
            case "1":
            case "2":
            case "3":
            case "4":
            case "5":
            case "6":
            case "7":
            case "8":
            case "9":
                if (!duplicate) _ = SwitchSpaceIndexAsync(int.Parse(key) - 1);
                return true;
            case "=":
            case "+":
                if (!duplicate) _ = AdjustPageZoomAsync(0.1);
                return true;
            case "-":
                if (!duplicate) _ = AdjustPageZoomAsync(-0.1);
                return true;
            case "0":
                if (!duplicate) _ = ResetPageZoomAsync();
                return true;
            case "S+l":
                if (!duplicate) ToggleAds();
                return true;
            case "S+m":
                if (!duplicate) OpenCommandPalette();
                return true;
            case "S+d":
                if (!duplicate) ToggleDarkSite();
                return true;
            case "S+r":
                if (!duplicate) { CloseOverlays(); _ = ToggleReaderAsync(); }
                return true;
            case "S+s":
                if (!duplicate)
                {
                    _settings.VerticalTabs = !_settings.VerticalTabs;
                    ApplyLayoutState(animate: true);
                    QueueSave();
                }
                return true;
            case "S+p":
                if (!duplicate) _ = FloatVideoInTabAsync(_active ?? _mediaTab);
                return true;
            case "n":
                if (!duplicate) OpenNewWindow();   // MainWindow.Windows.cs
                return true;
            case "S+n":
                if (!duplicate) _ = OpenPrivateTabAsync();
                return true;
            case "S+h":
                if (!duplicate) _ = StartPickerAsync();
                return true;
            case "S+c":
                if (!duplicate && !string.IsNullOrEmpty(_active?.Url))
                {
                    try { Clipboard.SetText(_active.Url); ShowToast("Address copied"); } catch { }
                }
                return true;
            case "S+[":
                if (!duplicate) _ = CycleTabAsync(-1);
                return true;
            case "S+]":
                if (!duplicate) _ = CycleTabAsync(1);
                return true;
            case ",":
                if (!duplicate) _ = TryHandleAddressCommandAsync(">settings");
                return true;
            case "S+e":
                if (!duplicate) OpenExtensionsWindow();
                return true;
            case "z":
                if (!duplicate && !(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase))
                    _ = ReopenLastClosedTabAsync();
                return true;
            case "k":
                if (!duplicate) OpenTabSwitcher();
                return true;
            case "S+a":
                if (!duplicate) OpenTabSwitcher();
                return true;
            case "f":
                if (!duplicate) OpenFindBar();
                return true;
            case "p":
                if (!duplicate) PrintActive();
                return true;
            case "u":
                if (!duplicate) _ = ViewSourceAsync();
                return true;
            case "S+f":
                if (!duplicate) _ = FindInAllTabsAsync();
                return true;
            case "S+i":
                if (!duplicate) OpenDevTools();
                return true;
            case "y":
                if (!duplicate && !(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)) OpenHistoryTab();
                return true;
            case "S+b":
                if (!duplicate) ToggleBookmark();
                return true;
            case "S+o":
                if (!duplicate) OpenBookmarksPanel();
                return true;
            case "S+j":
                if (!duplicate) OpenDownloadsPanel();
                return true;
            case "S+k":
                if (!duplicate) ToggleKeepAwakeForHost(_active?.Url);
                return true;
            case "S+y":
                if (!duplicate) DuplicateActiveTab();
                return true;
            case "S+v":
                if (!duplicate) PasteAndGo();
                return true;
            case "S+u":
                if (!duplicate) OpenHiddenHerePanel();
                return true;
            case "S+x":
                if (!duplicate) CycleSplit();
                return true;
            case "hardreload":
                if (!duplicate) HardReloadActive();
                return true;
            default:
                return false;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_kioskActive && KioskEscape()) { e.Handled = true; return; }   // MainWindow.Kiosk.cs
            if (SpaceEditPopover.Visibility == Visibility.Visible)
            {
                SpaceEditPopover.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (SpaceColorPopover.Visibility == Visibility.Visible)
            {
                SpaceColorPopover.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (AnyOverlayOpen())
            {
                CloseOverlays();
                e.Handled = true;
                return;
            }
        }

        var mods = Keyboard.Modifiers;
        if (e.Key == Key.Delete && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            HandleShortcut("cleardata", true);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F11 && mods == ModifierKeys.None)
        {
            ToggleWindowFullscreen();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F7 && mods == ModifierKeys.None)
        {
            ToggleCaretBrowsing();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F12 && mods == ModifierKeys.None)
        {
            OpenDevTools();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5 && mods == ModifierKeys.None)
        {
            ReloadActive();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5 && (mods == ModifierKeys.Control || mods == ModifierKeys.Shift || mods == (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            HardReloadActive();   // reload from origin, ignoring the cache
            e.Handled = true;
            return;
        }
        if ((mods & ModifierKeys.Control) != 0 && (mods & ModifierKeys.Alt) != 0)
        {
            Key ak = e.Key == Key.System ? e.SystemKey : e.Key;
            if (ak == Key.Left) { _ = SwitchSpaceByAsync(-1); e.Handled = true; return; }
            if (ak == Key.Right) { _ = SwitchSpaceByAsync(1); e.Handled = true; return; }
        }
        if ((mods & ModifierKeys.Alt) != 0 && (mods & ModifierKeys.Control) == 0)
        {
            if (e.SystemKey == Key.Left) { GoBackActive(); e.Handled = true; return; }
            if (e.SystemKey == Key.Right) { GoForwardActive(); e.Handled = true; return; }
            if (e.SystemKey == Key.S) { ToggleSidePanel(); e.Handled = true; return; }   // MainWindow.SidePanel.cs
            if (e.SystemKey == Key.V) { ToggleVoiceSearch(); e.Handled = true; return; }   // MainWindow.Voice.cs
            if (e.SystemKey == Key.Home) { GoHome(); e.Handled = true; return; }   // MainWindow.Home.cs
        }

        if ((mods & ModifierKeys.Control) == 0 || (mods & ModifierKeys.Alt) != 0) return;
        bool shift = (mods & ModifierKeys.Shift) != 0;

        Key k = e.Key == Key.System ? e.SystemKey : e.Key;

        if (k == Key.Tab)
        {
            _ = CycleTabAsync(shift ? -1 : 1);
            e.Handled = true;
            return;
        }

        string? name = k switch
        {
            Key.L => "l",
            Key.T => "t",
            Key.W => "w",
            Key.S => "s",
            Key.D => "d",
            Key.A => "a",
            Key.R => "r",
            Key.H => "h",
            Key.P => "p",
            Key.I => "i",
            Key.N => "n",
            Key.E => "e",
            Key.C => "c",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemComma => ",",
            Key.Z => "z",
            Key.K => "k",
            Key.F => "f",
            Key.Y => "y",
            Key.B => "b",
            Key.O => "o",
            Key.J => "j",
            Key.V => "v",
            Key.M => "m",
            Key.U => "u",
            Key.X => "x",
            Key.D1 or Key.NumPad1 => "1",
            Key.D2 or Key.NumPad2 => "2",
            Key.D3 or Key.NumPad3 => "3",
            Key.D4 or Key.NumPad4 => "4",
            Key.D5 or Key.NumPad5 => "5",
            Key.D6 or Key.NumPad6 => "6",
            Key.D7 or Key.NumPad7 => "7",
            Key.D8 or Key.NumPad8 => "8",
            Key.D9 or Key.NumPad9 => "9",
            Key.OemPlus or Key.Add => "+",
            Key.OemMinus or Key.Subtract => "-",
            Key.D0 or Key.NumPad0 => "0",
            _ => null,
        };
        if (name is null && shift && k >= Key.A && k <= Key.Z) name = ((char)('a' + (k - Key.A))).ToString();   // custom Ctrl+Shift+letter
        if (name is null) return;
        if (shift && !IsCustomCombo("S+" + name) && name is not ("i" or "a" or "d" or "r" or "t" or "s" or "p" or "n" or "h" or "e" or "c" or "[" or "]" or "b" or "o" or "j" or "k" or "y" or "v" or "u" or "x" or "f" or "l" or "m")) return;
        if (!shift && name is "b" or "o" or "j" or "v" or "x" or "i") return;   // plain Ctrl+B/O/J/V/U/X stay with the page
        if (!shift && name is "c" or "[" or "]") return; // plain Ctrl+C stays "copy"
        if (!shift && name == "z" && Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
        if (!shift && name == "a") return; // plain Ctrl+A stays "select all"

        if (HandleShortcut(name, shift)) e.Handled = true;
    }

    private async Task CycleTabAsync(int delta)
    {
        if (_current is null || _current.Tabs.Count < 2 || _active is null) return;
        int idx = _current.Tabs.IndexOf(_active);
        if (idx < 0) return;
        int next = ((idx + delta) % _current.Tabs.Count + _current.Tabs.Count) % _current.Tabs.Count;
        CloseOverlays();
        await ActivateTabAsync(_current.Tabs[next]);
    }
}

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
        // ---------------------------------------------------------------- messages from pages

    private static string Prop(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private void OnWebMessage(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            string? json = e.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(json)) return;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string type = Prop(root, "type");
            if (type.StartsWith("history.", StringComparison.Ordinal))
            {
                if (IsHistoryUrl(e.Source)) OnHistoryMessage(tab, type, root);   // no web page may read or delete history
                return;
            }
            switch (type)
            {
                case "readerPrefs":
                    if (root.TryGetProperty("fontSize", out var rfs) && rfs.ValueKind == JsonValueKind.Number) _settings.ReaderFontSize = Math.Clamp(rfs.GetInt32(), 13, 34);
                    string rff = Prop(root, "fontFamily");
                    if (rff.Length > 0 && rff.Length < 80) _settings.ReaderFontFamily = rff;
                    string rth = Prop(root, "theme");
                    if (rth is "Paper" or "White" or "Sepia" or "Dark") _settings.ReaderTheme = rth;
                    if (root.TryGetProperty("width", out var rw) && rw.ValueKind == JsonValueKind.Number) _settings.ReaderWidth = Math.Clamp(rw.GetInt32(), 480, 1100);
                    QueueSave();
                    RefreshSettingsControlValues();
                    break;
                case "hide":
                    AddHiddenSelector(UrlUtil.HostOf(tab.Url), Prop(root, "selector"));
                    break;
                case "peek":
                    if (tab == _active) _ = ShowPeekAsync(Prop(root, "url"));
                    break;
                case "key":
                    if (tab == _active)
                    {
                        bool shift = root.TryGetProperty("shift", out var sh) && sh.ValueKind == JsonValueKind.True;
                        HandleShortcut(Prop(root, "key"), shift);
                    }
                    break;
                case "viz":
                    if (tab == _vizTab) OnVizFrame(root);
                    break;
                case "gesture":
                    if (tab == _active) HandleGesture(Prop(root, "seq"));
                    break;
                case "esc":
                    if (_kioskActive && tab == _active) KioskEscape();
                    break;
                case "caret":
                    if (tab == _active) ToggleCaretBrowsing();
                    break;
                case "swipe":
                    if (tab == _active && !AnyOverlayOpen()) OnSwipeDelta(1, SwipeDx(root));
                    break;
                case "nav":
                    if (tab == _active && !AnyOverlayOpen())
                    {
                        int ndir = root.TryGetProperty("dir", out var nd) && nd.ValueKind == JsonValueKind.Number ? nd.GetInt32() : 1;
                        HandleNavSwipe(1, ndir);   // one swipe = back / forward
                    }
                    break;
                case "space":
                    if (tab == _active && _settings.HoldSwipeForHistory)
                    {
                        var now = DateTime.UtcNow;
                        if ((now - _lastSwipe).TotalMilliseconds > 450)
                        {
                            _lastSwipe = now;
                            int dir = root.TryGetProperty("dir", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 1;
                            _ = SwitchSpaceByAsync(dir >= 0 ? 1 : -1);
                        }
                    }
                    break;
                case "ext.install":
                    {
                        var storeRef = ExtensionStore.StoreRefFromUrl(e.Source);
                        if (storeRef is not { } expected) break;

                        string extId = Prop(root, "id");
                        string extStore = Prop(root, "store");
                        if (!string.Equals(extId, expected.Id, StringComparison.OrdinalIgnoreCase)
                            || !string.Equals(extStore, expected.Store, StringComparison.OrdinalIgnoreCase))
                            break;

                        if (ExtensionStore.Load().Any(x => x.Id == expected.Id))
                        {
                            OpenExtensionsWindow();
                        }
                        else
                        {
                            ShowToast("Add this extension to Lemnis?", () => _ = InstallFromStorePageAsync(expected.Id, expected.Store), "Add", 15);
                        }
                    }
                    break;
            }
        }
        catch
        {
            // ignore malformed messages
        }
    }

    // ---------------------------------------------------------------- link peek

    private async Task ShowPeekAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return;

        ClosePeekView();
        _peekUrl = u.AbsoluteUri;
        PeekUrlText.Text = _peekUrl;
        ShowOverlay(PeekOverlay);

        var view = new WebView2();
        _peekView = view;
        PeekHost.Children.Add(view);
        try
        {
            var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? "Default");
            await view.EnsureCoreWebView2Async(env);
            if (_peekView != view) return;
            var core = view.CoreWebView2;
            core.NewWindowRequested += (s, e) =>
            {
                e.Handled = true;
                if (!string.IsNullOrEmpty(e.Uri)) core.Navigate(e.Uri);
            };
            core.Navigate(_peekUrl);
        }
        catch
        {
            // peek is optional
        }
    }

    private void ClosePeekView()
    {
        if (_peekView is null) return;
        PeekHost.Children.Remove(_peekView);
        KillView(_peekView);
        _peekView = null;
    }
}

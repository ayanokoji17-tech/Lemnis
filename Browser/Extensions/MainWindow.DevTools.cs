using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Lemnis;

// Developer tools + View source (0.14.9).
//  F12 / Ctrl+Shift+I / page menu / ">devtools" → WebView2's DevTools window for the active page.
//  Ctrl+U / page menu / ">source" → a window with the page's original HTML. It is fetched INSIDE the page (same cookies and
//  cache, so signed-in pages show what you got), via the DevTools protocol so the promise can be awaited; if that fails
//  (POST result, blocked fetch) it falls back to the current DOM and says so.
public partial class MainWindow
{
    partial void AddMoreTools(ContextMenu menu, bool page)
    {
        var more = new MenuItem { Header = "More tools" };
        var dev = new MenuItem { Header = "Developer tools", InputGestureText = "F12", IsEnabled = page };
        dev.Click += (_, _) => OpenDevTools();
        var src = new MenuItem { Header = "View page source", InputGestureText = "Ctrl+U", IsEnabled = page };
        src.Click += (_, _) => _ = ViewSourceAsync();
        var diag = new MenuItem { Header = "Engine check (DRM, passkeys, RAM)" };
        diag.Click += (_, _) => _ = TryHandleAddressCommandAsync(">diag");
        more.Items.Add(dev);
        more.Items.Add(src);
        more.Items.Add(diag);
        AddMoreToolsExtra(more, page);
        menu.Items.Add(more);
    }

    /// <summary>Hook for later versions to add items under "More tools" (task manager...).</summary>
    partial void AddMoreToolsExtra(MenuItem more, bool page);

    private void OpenDevTools()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) { ShowToast("Open a page first"); return; }
        try
        {
            core.Settings.AreDevToolsEnabled = true;
            core.OpenDevToolsWindow();
        }
        catch { ShowToast("Developer tools are not available"); }
    }

    private async Task ViewSourceAsync()
    {
        var tab = _active;
        var core = tab?.View.CoreWebView2;
        if (tab is null || core is null || string.IsNullOrEmpty(tab.Url)) { ShowToast("Open a page first"); return; }

        string source = "";
        bool fromDom = false;
        try
        {
            const string expr = "fetch(location.href,{cache:'force-cache',credentials:'include'}).then(function(r){return r.text();})";
            string args = JsonSerializer.Serialize(new { expression = expr, awaitPromise = true, returnByValue = true });
            string json = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", args);
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.TryGetProperty("result", out var r) && r.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String)
                source = v.GetString() ?? "";
        }
        catch { }

        if (source.Length == 0)
        {
            try
            {
                string raw = await core.ExecuteScriptAsync("document.documentElement ? document.documentElement.outerHTML : ''");
                source = JsonSerializer.Deserialize<string>(raw) ?? "";
                fromDom = true;
            }
            catch { }
        }
        if (source.Length == 0) { ShowToast("Could not read this page's source"); return; }

        ShowSourceWindow(tab.Url, source, fromDom);
    }

    private void ShowSourceWindow(string url, string source, bool fromDom)
    {
        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = "Source: " + url,
            Width = 980,
            Height = 720,
            Owner = this,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Foreground = fg,
            Icon = Icon,
        };
        var root = new DockPanel { Margin = new Thickness(10) };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
        var copy = MakeDialogButton("Copy all");
        var wrap = new CheckBox { Content = "Wrap lines", IsChecked = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0), Foreground = fg };
        DockPanel.SetDock(copy, Dock.Right);
        DockPanel.SetDock(wrap, Dock.Right);
        top.Children.Add(copy);
        top.Children.Add(wrap);
        int lines = source.Count(c => c == '\n') + 1;
        top.Children.Add(new TextBlock
        {
            Text = $"{url}  ·  {lines:N0} lines" + (fromDom ? "  ·  current page (DOM), the original could not be fetched" : ""),
            Foreground = subtle,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        var box = new TextBox
        {
            Text = source,
            IsReadOnly = true,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New"),
            FontSize = 12,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = card,
            Foreground = fg,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8),
        };
        wrap.Checked += (_, _) => box.TextWrapping = TextWrapping.Wrap;
        wrap.Unchecked += (_, _) => box.TextWrapping = TextWrapping.NoWrap;
        copy.Click += (_, _) => { try { Clipboard.SetText(source); ShowToast("Source copied"); } catch { } };
        win.KeyDown += (_, e) => { if (e.Key == Key.Escape) win.Close(); };
        root.Children.Add(box);
        win.Content = root;
        win.Show();
    }
}

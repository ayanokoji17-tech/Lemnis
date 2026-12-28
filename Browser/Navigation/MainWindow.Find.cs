using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Lemnis;

// Find in page (Ctrl+F): a small borderless window at the top right of the page area, because a WPF
// control cannot draw over the WebView2 HWND (airspace). Uses window.find() plus a match counter.
public partial class MainWindow
{
    private Window? _findWin;
    private TextBox? _findBox;
    private TextBlock? _findCount;

    private void OpenFindBar()
    {
        if (_active?.View.CoreWebView2 == null || AnyOverlayOpen()) return;
        if (_findWin != null && _findBox != null)
        {
            _findWin.Activate();
            _findBox.Focus();
            _findBox.SelectAll();
            return;
        }

        var (bg, fg, card, subtle) = DialogColors();
        const double W = 360, H = 46;
        var win = new Window
        {
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false,
            Owner = this,
            Width = W,
            Height = H,
            Background = bg,
            BorderBrush = subtle,
            BorderThickness = new Thickness(1),
            WindowStartupLocation = WindowStartupLocation.Manual,
        };

        try
        {
            var p = WebArea.PointToScreen(new Point(WebArea.ActualWidth, 0));
            var src = PresentationSource.FromVisual(this);
            if (src?.CompositionTarget != null) p = src.CompositionTarget.TransformFromDevice.Transform(p);
            win.Left = Math.Max(0, p.X - W - 16);
            win.Top = p.Y + 8;
        }
        catch
        {
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        var row = new Grid { Margin = new Thickness(8, 6, 8, 6) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var box = new TextBox
        {
            Padding = new Thickness(8, 4, 8, 4),
            Background = card,
            Foreground = fg,
            CaretBrush = fg,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        var count = new TextBlock { Foreground = subtle, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 6, 0), MinWidth = 54 };
        var prev = MakeDialogButton("\u2191");
        var next = MakeDialogButton("\u2193");
        var close = MakeDialogButton("\u2715");
        prev.ToolTip = "Previous (Shift+Enter)";
        next.ToolTip = "Next (Enter)";
        close.ToolTip = "Close (Esc)";
        prev.Margin = new Thickness(0, 0, 3, 0);
        next.Margin = new Thickness(0, 0, 3, 0);
        Grid.SetColumn(count, 1);
        Grid.SetColumn(prev, 2);
        Grid.SetColumn(next, 3);
        Grid.SetColumn(close, 4);
        row.Children.Add(box);
        row.Children.Add(count);
        row.Children.Add(prev);
        row.Children.Add(next);
        row.Children.Add(close);
        win.Content = row;

        _findWin = win;
        _findBox = box;
        _findCount = count;

        box.TextChanged += (_, _) => _ = FindInPageAsync(false, true);
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                _ = FindInPageAsync((Keyboard.Modifiers & ModifierKeys.Shift) != 0, false);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                win.Close();
                e.Handled = true;
            }
        };
        prev.Click += (_, _) => _ = FindInPageAsync(true, false);
        next.Click += (_, _) => _ = FindInPageAsync(false, false);
        close.Click += (_, _) => win.Close();
        win.Closed += async (_, _) =>
        {
            _findWin = null;
            _findBox = null;
            _findCount = null;
            try
            {
                var core = _active?.View.CoreWebView2;
                if (core != null) await core.ExecuteScriptAsync("window.getSelection().removeAllRanges()");
            }
            catch { }
        };

        win.Show();
        // pre-fill with the page's current selection, if any
        _ = PrefillFindAsync(box);
        box.Focus();
    }

    private async Task PrefillFindAsync(TextBox box)
    {
        try
        {
            var core = _active?.View.CoreWebView2;
            if (core == null) return;
            string res = await core.ExecuteScriptAsync("String(window.getSelection ? window.getSelection().toString() : '')");
            string? sel = JsonSerializer.Deserialize<string>(res);
            if (!string.IsNullOrWhiteSpace(sel) && sel.Length <= 120 && box.Text.Length == 0)
            {
                box.Text = sel.Trim();
                box.SelectAll();
            }
        }
        catch { }
    }

    private async Task FindInPageAsync(bool backwards, bool fresh)
    {
        var core = _active?.View.CoreWebView2;
        var box = _findBox;
        var label = _findCount;
        if (core == null || box == null || label == null) return;

        string q = box.Text;
        try
        {
            if (q.Length == 0)
            {
                await core.ExecuteScriptAsync("window.getSelection().removeAllRanges()");
                label.Text = "";
                return;
            }
            string js =
                "(function(q,back,fresh){" +
                "if(fresh){window.getSelection().removeAllRanges();}" +
                "var found=window.find(q,false,back,true,false,true,false);" +
                "var t=(document.body?document.body.innerText:'').toLowerCase();var l=q.toLowerCase();var n=0,i=0;" +
                "if(l.length>0){while((i=t.indexOf(l,i))>=0){n++;i+=l.length;}}" +
                "return JSON.stringify({found:found,n:n});" +
                "})(" + JsonSerializer.Serialize(q) + "," + (backwards ? "true" : "false") + "," + (fresh ? "true" : "false") + ")";
            string res = await core.ExecuteScriptAsync(js);
            string? inner = JsonSerializer.Deserialize<string>(res);
            if (inner == null) return;
            using var doc = JsonDocument.Parse(inner);
            int n = doc.RootElement.TryGetProperty("n", out var nv) && nv.ValueKind == JsonValueKind.Number ? nv.GetInt32() : 0;
            label.Text = n == 0 ? "No matches" : n + (n == 1 ? " match" : " matches");
        }
        catch
        {
            // page may be navigating; searching again later works
        }
    }
}

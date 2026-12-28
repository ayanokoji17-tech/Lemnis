using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

// Extension "toolbar": WebView2 has no toolbar of its own, so Lemnis draws a puzzle button next to the
// settings button (bottom left of the sidebar). The puzzle menu lists every enabled extension (open its popup,
// options, pin it). Pinned extensions get their own icon button beside the puzzle; clicking one opens its popup
// in a small window anchored to that button (it closes when you click elsewhere, like Chrome's popups).
// Limitation: a popup asking for "the active tab" sees its own window, not the page (WebView2 has no such hook).
public partial class MainWindow
{
    private StackPanel? _extDock;
    private Button? _puzzleButton;
    private Button? _darkModeButton;
    private readonly Dictionary<string, ImageSource?> _extIcons = new();
    private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

    private void BuildExtensionDock(Grid host)
    {
        if (_slidersButton == null || _extDock != null) return;
        host.Children.Remove(_slidersButton);
        _extDock = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        _extDock.Children.Add(_slidersButton);
        _puzzleButton = new Button
        {
            Content = "\uEA86",
            FontFamily = new FontFamily(IconFont),
            ToolTip = "Extensions",
            Style = (Style)FindResource("GhostButton"),
        };
        _puzzleButton.Click += (_, _) => ShowExtensionMenu();
        _extDock.Children.Add(_puzzleButton);
        _darkModeButton = new Button
        {
            Content = "\uE708",
            FontFamily = new FontFamily(IconFont),
            ToolTip = "Dark mode for this site",
            Style = (Style)FindResource("GhostButton"),
        };
        _darkModeButton.Click += (_, _) => ToggleDarkSite();
        _extDock.Children.Add(_darkModeButton);
        host.Children.Add(_extDock);
        RefreshExtensionDock();
    }

    private void UpdateDarkModeDockButton(bool dark)
    {
        if (_darkModeButton == null) return;
        _darkModeButton.Content = dark ? "\uE706" : "\uE708";
        _darkModeButton.ToolTip = dark ? "Light mode for this site" : "Dark mode for this site";
    }

    private static string? PickIconPath(JsonElement icons)
    {
        string? best = null;
        int bestSize = -1;
        foreach (var p in icons.EnumerateObject())
        {
            if (p.Value.ValueKind != JsonValueKind.String) continue;
            int.TryParse(p.Name, out int size);
            // prefer the smallest icon that is at least 32 px, else the biggest one
            bool better = best == null
                || (bestSize < 32 && size > bestSize)
                || (bestSize >= 32 && size >= 32 && size < bestSize);
            if (better) { best = p.Value.GetString(); bestSize = size; }
        }
        return best;
    }

    private ImageSource? ExtIcon(ExtensionRecord rec)
    {
        if (_extIcons.TryGetValue(rec.Id, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            string manifest = Path.Combine(rec.Folder, "manifest.json");
            if (File.Exists(manifest))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifest),
                    new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
                var root = doc.RootElement;
                string? rel = null;
                if (root.TryGetProperty("icons", out var icons) && icons.ValueKind == JsonValueKind.Object)
                    rel = PickIconPath(icons);
                if (rel == null)
                {
                    foreach (var key in new[] { "action", "browser_action", "page_action" })
                    {
                        if (!root.TryGetProperty(key, out var act) || act.ValueKind != JsonValueKind.Object) continue;
                        if (!act.TryGetProperty("default_icon", out var di)) continue;
                        if (di.ValueKind == JsonValueKind.String) rel = di.GetString();
                        else if (di.ValueKind == JsonValueKind.Object) rel = PickIconPath(di);
                        if (rel != null) break;
                    }
                }
                if (rel != null)
                {
                    string baseDir = Path.GetFullPath(rec.Folder);
                    string full = Path.GetFullPath(Path.Combine(baseDir, rel.TrimStart('/', '\\').Replace('/', Path.DirectorySeparatorChar)));
                    if (full.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase) && File.Exists(full))
                    {
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.UriSource = new Uri(full);
                        bmp.EndInit();
                        bmp.Freeze();
                        img = bmp;
                    }
                }
            }
        }
        catch
        {
            // svg / broken icon: fall back to a letter
        }
        _extIcons[rec.Id] = img;
        return img;
    }

    private FrameworkElement ExtIconVisual(ExtensionRecord rec, double size)
    {
        var src = ExtIcon(rec);
        if (src != null) return new Image { Source = src, Width = size, Height = size, Stretch = Stretch.Uniform };
        string letter = string.IsNullOrWhiteSpace(rec.Name) ? "?" : rec.Name.Trim().Substring(0, 1).ToUpperInvariant();
        return new TextBlock { Text = letter, FontWeight = FontWeights.SemiBold, FontSize = size * 0.8, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    }

    /// <summary>Rebuilds the pinned-extension icons. Called at startup and whenever extensions change.</summary>
    private void RefreshExtensionDock()
    {
        if (_extDock == null) return;
        try
        {
            while (_extDock.Children.Count > 3) _extDock.Children.RemoveAt(3);
            if (!_settings.ExtensionsEnabled) return;
            foreach (var rec in ExtensionStore.Load().Where(r => r.Enabled && _settings.PinnedExtensions.Contains(r.Id)))
            {
                var r = rec;
                var btn = new Button
                {
                    Content = ExtIconVisual(r, 16),
                    ToolTip = r.Name,
                    Style = (Style)FindResource("GhostButton"),
                };
                btn.Click += (_, _) => OpenAnchoredExtensionPopup(r, btn);
                _extDock.Children.Add(btn);
            }
        }
        catch
        {
            // the dock is cosmetic
        }
    }

    private void ShowExtensionMenu()
    {
        if (_puzzleButton == null) return;
        var menu = new ContextMenu { PlacementTarget = _puzzleButton, Placement = PlacementMode.Top };

        List<ExtensionRecord> recs;
        try { recs = ExtensionStore.Load().Where(r => r.Enabled).ToList(); } catch { recs = new(); }

        if (!_settings.ExtensionsEnabled)
            menu.Items.Add(new MenuItem { Header = "Extensions are turned off in settings", IsEnabled = false });
        else if (recs.Count == 0)
            menu.Items.Add(new MenuItem { Header = "No extensions yet", IsEnabled = false });

        foreach (var rec in recs)
        {
            var r = rec;
            var mi = new MenuItem { Header = r.Name, Icon = ExtIconVisual(r, 16) };
            if (r.PopupPage.Length > 0)
            {
                var open = new MenuItem { Header = "Open" };
                open.Click += (_, _) => OpenAnchoredExtensionPopup(r, _puzzleButton!);
                mi.Items.Add(open);
            }
            if (r.OptionsPage.Length > 0)
            {
                var opts = new MenuItem { Header = "Options" };
                opts.Click += async (_, _) => await AddTabAsync(ExtUrl(r, r.OptionsPage));
                mi.Items.Add(opts);
            }
            bool pinned = _settings.PinnedExtensions.Contains(r.Id);
            var pin = new MenuItem { Header = pinned ? "Unpin from the icon row" : "Pin to the icon row" };
            pin.Click += (_, _) =>
            {
                if (!_settings.PinnedExtensions.Remove(r.Id)) _settings.PinnedExtensions.Add(r.Id);
                QueueSave();
                RefreshExtensionDock();
            };
            mi.Items.Add(pin);
            menu.Items.Add(mi);
        }

        menu.Items.Add(new Separator());
        var keeper = new MenuItem { Header = "Choose a password manager..." };
        keeper.Click += (_, _) => OpenSetupWizard(0, keeperOnly: true);
        menu.Items.Add(keeper);
        var manage = new MenuItem { Header = "Manage extensions..." };
        manage.Click += (_, _) => OpenExtensionsWindow();
        menu.Items.Add(manage);
        var store = new MenuItem { Header = "Chrome Web Store..." };
        store.Click += async (_, _) => await AddTabAsync("https://chromewebstore.google.com/");
        menu.Items.Add(store);
        menu.IsOpen = true;
    }

    private async void OpenAnchoredExtensionPopup(ExtensionRecord rec, FrameworkElement anchor)
    {
        if (rec.PopupPage.Length == 0)
        {
            if (rec.OptionsPage.Length > 0) await AddTabAsync(ExtUrl(rec, rec.OptionsPage));
            else ShowToast(rec.Name + " has no popup");
            return;
        }

        var (bg, _, _, subtle) = DialogColors();
        const double W = 380, H = 560;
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
            Title = rec.Name,
            WindowStartupLocation = WindowStartupLocation.Manual,
        };

        try
        {
            var dev = anchor.PointToScreen(new Point(0, 0));
            var src = PresentationSource.FromVisual(anchor);
            var p = src?.CompositionTarget != null ? src.CompositionTarget.TransformFromDevice.Transform(dev) : dev;
            var wa = SystemParameters.WorkArea;
            win.Left = Math.Min(Math.Max(wa.Left, p.X), wa.Right - W);
            win.Top = Math.Min(Math.Max(wa.Top, p.Y - H - 4), wa.Bottom - H);
        }
        catch
        {
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        var wv = new WebView2 { DefaultBackgroundColor = WebViewBackColor() };
        win.Content = wv;
        bool activated = false;
        win.Activated += (_, _) => activated = true;
        win.Deactivated += (_, _) => { if (activated && win.IsLoaded) { try { win.Close(); } catch { } } };
        win.Closed += (_, _) => { try { wv.Dispose(); } catch { } };
        win.Show();

        try
        {
            var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? _settings.ActiveSpace);
            await wv.EnsureCoreWebView2Async(env);
            var core = wv.CoreWebView2;
            core.NewWindowRequested += (_, ne) =>
            {
                ne.Handled = true;
                if (!string.IsNullOrEmpty(ne.Uri)) _ = AddTabAsync(ne.Uri);
            };
            core.WindowCloseRequested += (_, _) => { try { win.Close(); } catch { } };
            core.Navigate(ExtUrl(rec, rec.PopupPage));
        }
        catch (Exception ex)
        {
            try { win.Close(); } catch { }
            ShowToast("Could not open the popup: " + Trunc(ex.Message, 80));
        }
    }
}

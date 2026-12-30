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
        // ---------------------------------------------------------------- split screen & popups

    // split view: MainWindow.Split.cs (layout tree), MainWindow.SplitDrag.cs (drag a tab onto the page)

    private static bool IsAuthPopupUri(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return false;
        string lower = uri.ToLowerInvariant();
        return lower.Contains("://accounts.google.com")
            || lower.Contains("://login.microsoftonline.com")
            || lower.Contains("://appleid.apple.com")
            || lower.Contains("://github.com/login/oauth")
            || lower.Contains("/__/auth/handler")
            || lower.Contains("/oauth/")
            || lower.Contains("/oauth2/");
    }

    private static bool IsLinkedPopupRequest(CoreWebView2NewWindowRequestedEventArgs e)
    {
        var wf = e.WindowFeatures;
        if (wf.HasSize || wf.HasPosition) return true;
        if (!wf.ShouldDisplayMenuBar || !wf.ShouldDisplayToolbar || !wf.ShouldDisplayStatus) return true;
        if (string.IsNullOrEmpty(e.Uri) || e.Uri.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return true;
        return IsAuthPopupUri(e.Uri);
    }

    /// <summary>
    /// Opens a script popup as a small window whose WebView2 is connected to the opener (e.NewWindow), so
    /// OAuth sign-ins ("Continue with Google") can talk back to the page and call window.close().
    /// Same environment (profile) as the opener is mandatory for the link to work.
    /// </summary>
    private async Task OpenLinkedPopupAsync(CoreWebView2NewWindowRequestedEventArgs e, string spaceName, CoreWebView2? openerCore = null, bool isPrivate = false)
    {
        var deferral = e.GetDeferral();
        Window? win = null;
        try
        {
            var f = e.WindowFeatures;
            int w = f.HasSize && f.Width > 200 ? (int)Math.Min(f.Width, 1000) : 520;
            int h = f.HasSize && f.Height > 200 ? (int)Math.Min(f.Height, 850) : 680;
            var wv = new WebView2();
            win = new Window
            {
                Title = "Lemnis",
                Width = w,
                Height = h,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = (Brush)FindResource("PrimaryBrush"),
                Icon = Icon,
                Content = wv
            };
            var popup = win;
            popup.Closed += (_, _) => { try { wv.Dispose(); } catch { } };
            // Show before EnsureCoreWebView2Async so the WPF window HWND exists when WebView2 initializes.
            popup.Show();

            var env = openerCore?.Environment ?? await GetEnvironmentForSpaceAsync(spaceName);
            if (isPrivate)
            {
                var opts = env.CreateCoreWebView2ControllerOptions();
                opts.IsInPrivateModeEnabled = true;
                await wv.EnsureCoreWebView2Async(env, opts);
            }
            else
            {
                await wv.EnsureCoreWebView2Async(env);
            }
            var pc = wv.CoreWebView2;
            pc.DocumentTitleChanged += (_, _) => { try { popup.Title = pc.DocumentTitle; } catch { } };
            pc.WindowCloseRequested += (_, _) => { try { popup.Close(); } catch { } };   // window.close() after sign-in
            pc.DownloadStarting += (_, de) => HandleDownloadStarting(de);
            pc.NewWindowRequested += (_, ne) =>
            {
                if (IsLinkedPopupRequest(ne))
                {
                    _ = OpenLinkedPopupAsync(ne, spaceName, pc, isPrivate);
                    return;
                }
                ne.Handled = true;
                if (!string.IsNullOrEmpty(ne.Uri)) _ = AddTabAsync(ne.Uri, spaceName, true);
            };

            e.NewWindow = pc;
            e.Handled = true;
            popup.Activate();
        }
        catch
        {
            // could not build the linked popup: fall back to a normal tab so the click is not lost
            e.Handled = true;
            try { win?.Close(); } catch { }
            if (!string.IsNullOrEmpty(e.Uri)) _ = AddTabAsync(e.Uri, spaceName, true);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void OpenPopupWindow(string uri, CoreWebView2WindowFeatures features)
    {
        int w = features.HasSize && features.Width > 200 ? (int)Math.Min(features.Width, 1000) : 540;
        int h = features.HasSize && features.Height > 200 ? (int)Math.Min(features.Height, 850) : 640;
        var win = new Window
        {
            Title = "Lemnis",
            Width = w,
            Height = h,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("PrimaryBrush"),
            Icon = Icon
        };
        var wv = new WebView2();
        win.Content = wv;
        win.Closed += (_, _) => { try { wv.Dispose(); } catch { } };
        win.Show();
        try
        {
            var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? "Default");
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.DocumentTitleChanged += (_, _) => win.Title = wv.CoreWebView2.DocumentTitle;
            wv.CoreWebView2.Navigate(uri);
        }
        catch { }
    }

    // ---------------------------------------------------------------- idle suspension
}

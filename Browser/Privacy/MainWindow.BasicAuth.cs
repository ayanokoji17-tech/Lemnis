using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Website login prompt (0.14.28): HTTP basic-auth challenges (routers, company sites) show a small sign-in dialog
// instead of a blank 401 page. Cancel leaves the page unauthenticated.
public partial class MainWindow
{
    private void WireBasicAuth(CoreWebView2 core)
    {
        core.BasicAuthenticationRequested += (s, e) =>
        {
            var deferral = e.GetDeferral();
            try
            {
                string host = "";
                try { host = new Uri(e.Uri).Host; } catch { }
                var creds = AskWebsiteLogin(host, e.Challenge);
                if (creds is null) e.Cancel = true;
                else
                {
                    e.Response.UserName = creds.Value.user;
                    e.Response.Password = creds.Value.pass;
                }
            }
            catch { e.Cancel = true; }
            finally { deferral.Complete(); }
        };
    }

    private (string user, string pass)? AskWebsiteLogin(string host, string challenge)
    {
        var (bg, fg, _, subtle) = DialogColors();
        var head = new TextBlock { Text = "Sign in to " + (host.Length > 0 ? host : "this site"), Foreground = fg,
            FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) };
        var note = new TextBlock { Text = string.IsNullOrWhiteSpace(challenge) ? "This site asks for a user name and password." : challenge,
            Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        var user = new TextBox { Margin = new Thickness(0, 0, 0, 8) };
        var pass = new PasswordBox { Margin = new Thickness(0, 0, 0, 12) };
        var ok = MakeDialogButton("Sign in");
        ok.IsDefault = true;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(head);
        panel.Children.Add(note);
        panel.Children.Add(new TextBlock { Text = "User name", Foreground = fg, Margin = new Thickness(0, 0, 0, 2) });
        panel.Children.Add(user);
        panel.Children.Add(new TextBlock { Text = "Password", Foreground = fg, Margin = new Thickness(0, 0, 0, 2) });
        panel.Children.Add(pass);
        panel.Children.Add(ok);
        var win = new Window { Title = "Sign in", Owner = this, Content = panel, Background = bg, Width = 340,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ok.Click += (_, _) => win.DialogResult = true;
        win.Loaded += (_, _) => user.Focus();
        return win.ShowDialog() == true ? (user.Text, pass.Password) : null;
    }
}

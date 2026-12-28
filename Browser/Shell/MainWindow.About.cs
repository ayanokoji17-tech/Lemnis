using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// About: disclaimer, privacy note and third-party notices (embedded in the exe so they travel with every copy).
public partial class MainWindow
{
    private static string EmbeddedText(string name)
    {
        using var s = typeof(MainWindow).Assembly.GetManifestResourceStream(name);
        if (s is null) return "";
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    private void OpenAboutWindow()
    {
        var (bg, fg, card, _) = DialogColors();
        var box = new TextBox
        {
            Text = EmbeddedText("about.txt") + "\n\n" + EmbeddedText("notices.txt"),
            IsReadOnly = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Background = card, Foreground = fg, Padding = new Thickness(10), Margin = new Thickness(12)
        };
        new Window
        {
            Title = "About Lemnis", Owner = this, Content = box, Background = bg,
            Width = 640, Height = 620, WindowStartupLocation = WindowStartupLocation.CenterOwner
        }.ShowDialog();
    }
}

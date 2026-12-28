using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace Lemnis;

// PIN lock (0.14.46): Settings > Privacy > Browser lock. With a PIN set, the browser asks for it at startup and
// (optionally) after the PC has had no keyboard/mouse input for N minutes (GetLastInputInfo, checked every 20 s).
// While locked the whole window content is hidden (this also hides the WebView2 pages) and a full-window lock screen
// covers it. The PIN is stored only as a salted PBKDF2-SHA256 hash. Forgotten PIN: delete LockPinHash from the
// settings file (see BrowserSettings.FilePath) — there is no other reset.
public partial class MainWindow
{
    private bool _locked;
    private DispatcherTimer? _idleLockTimer;

    [StructLayout(LayoutKind.Sequential)]
    private struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
    [DllImport("user32.dll")] private static extern bool GetLastInputInfo(ref LASTINPUTINFO plii);

    private static double IdleMinutes()
    {
        var info = new LASTINPUTINFO { cbSize = (uint)Marshal.SizeOf<LASTINPUTINFO>() };
        if (!GetLastInputInfo(ref info)) return 0;
        return unchecked((uint)Environment.TickCount - info.dwTime) / 60000.0;
    }

    private static string HashPin(string pin, byte[]? salt = null)
    {
        salt ??= RandomNumberGenerator.GetBytes(16);
        byte[] hash = Rfc2898DeriveBytes.Pbkdf2(pin, salt, 150_000, HashAlgorithmName.SHA256, 32);
        return Convert.ToBase64String(salt) + ":" + Convert.ToBase64String(hash);
    }

    private bool PinMatches(string pin)
    {
        try
        {
            var parts = _settings.LockPinHash.Split(':');
            if (parts.Length != 2) return false;
            byte[] salt = Convert.FromBase64String(parts[0]);
            byte[] want = Convert.FromBase64String(parts[1]);
            byte[] got = Rfc2898DeriveBytes.Pbkdf2(pin, salt, 150_000, HashAlgorithmName.SHA256, 32);
            return CryptographicOperations.FixedTimeEquals(want, got);
        }
        catch { return false; }
    }

    private bool HasPin => !string.IsNullOrEmpty(_settings.LockPinHash);

    private void WirePinLock()
    {
        Loaded += (_, _) =>
        {
            if (HasPin) Dispatcher.BeginInvoke(new Action(LockBrowser), DispatcherPriority.ContextIdle);
        };
        _idleLockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _idleLockTimer.Tick += (_, _) =>
        {
            if (_locked || !HasPin || _settings.LockAfterIdleMinutes <= 0) return;
            if (IdleMinutes() >= _settings.LockAfterIdleMinutes) LockBrowser();
        };
        _idleLockTimer.Start();
    }

    private void LockBrowser()
    {
        if (_locked || !HasPin) return;
        _locked = true;
        try { StopReadAloud(); } catch { }
        var content = Content as UIElement;
        var oldVis = content?.Visibility ?? Visibility.Visible;
        if (content != null) content.Visibility = Visibility.Hidden;   // hides the pages (HWNDs) too

        var (bg, fg, _, subtle) = DialogColors();
        var box = new PasswordBox { Width = 220, FontSize = 18, HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(6), Margin = new Thickness(0, 0, 0, 10) };
        var msg = new TextBlock { Foreground = subtle, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
        var unlock = MakeDialogButton("Unlock");
        unlock.IsDefault = true;
        unlock.Width = 220;
        var quit = MakeDialogButton("Close Lemnis");
        quit.Width = 220;
        quit.Margin = new Thickness(0, 8, 0, 0);
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(new TextBlock { Text = "🔒", FontSize = 40, HorizontalAlignment = HorizontalAlignment.Center,
            FontFamily = new System.Windows.Media.FontFamily("Segoe UI Emoji"), Margin = new Thickness(0, 0, 0, 8) });
        stack.Children.Add(new TextBlock { Text = "Lemnis is locked", Foreground = fg, FontSize = 18, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14) });
        stack.Children.Add(box);
        stack.Children.Add(msg);
        stack.Children.Add(unlock);
        stack.Children.Add(quit);

        bool max = WindowState == WindowState.Maximized;
        var win = new Window
        {
            Owner = this, Content = stack, Background = bg, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
            ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = max ? SystemParameters.WorkArea.Left : Left, Top = max ? SystemParameters.WorkArea.Top : Top,
            Width = max ? SystemParameters.WorkArea.Width : ActualWidth, Height = max ? SystemParameters.WorkArea.Height : ActualHeight,
        };
        int wrong = 0;
        bool ok = false;
        AddHelloUnlockButton(stack, () => { ok = true; win.Close(); });   // MainWindow.Hello.cs
        unlock.Click += async (_, _) =>
        {
            if (PinMatches(box.Password)) { ok = true; win.Close(); return; }
            box.Clear();
            wrong++;
            if (wrong >= 5)
            {
                unlock.IsEnabled = false;
                msg.Text = "Too many tries. Wait 30 seconds.";
                await Task.Delay(30_000);
                wrong = 0;
                unlock.IsEnabled = true;
                msg.Text = "";
            }
            else msg.Text = "Wrong PIN";
            box.Focus();
        };
        bool quitting = false;
        quit.Click += (_, _) => { quitting = true; win.Close(); };
        win.Closing += (_, e) => { if (!ok && !quitting) e.Cancel = true; };   // Alt+F4 cannot skip the lock
        win.Loaded += (_, _) => box.Focus();
        win.ShowDialog();

        _locked = false;
        if (quitting) { Close(); return; }
        if (content != null) content.Visibility = oldVis;
    }

    // ---------------------------------------------------------------- settings
    private static readonly string[] IdleLockChoices = { "Never", "5 minutes", "15 minutes", "30 minutes", "60 minutes" };

    private FrameworkElement PinSettingControl()
    {
        var b = MakeDialogButton(HasPin ? "Change or remove PIN…" : "Set PIN…");
        b.Click += (_, _) => { EditPinDialog(); b.Content = HasPin ? "Change or remove PIN…" : "Set PIN…"; };
        return b;
    }

    private void EditPinDialog()
    {
        var (bg, fg, _, subtle) = DialogColors();
        var panel = new StackPanel { Margin = new Thickness(16) };
        PasswordBox Field(string label)
        {
            panel.Children.Add(new TextBlock { Text = label, Foreground = fg, Margin = new Thickness(0, 0, 0, 2) });
            var p = new PasswordBox { Margin = new Thickness(0, 0, 0, 8) };
            panel.Children.Add(p);
            return p;
        }
        var current = HasPin ? Field("Current PIN") : null;
        var pin1 = Field(HasPin ? "New PIN (leave empty to remove the lock)" : "New PIN (4-12 digits)");
        var pin2 = Field("Repeat new PIN");
        var msg = new TextBlock { Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
            Text = "If you forget the PIN there is no reset inside the browser." };
        panel.Children.Add(msg);
        var save = MakeDialogButton("Save");
        save.IsDefault = true;
        panel.Children.Add(save);
        var win = new Window { Title = "Browser PIN", Owner = this, Content = panel, Background = bg, Width = 340,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        save.Click += (_, _) =>
        {
            if (current != null && !PinMatches(current.Password)) { msg.Text = "Current PIN is wrong."; return; }
            string p = pin1.Password;
            if (p.Length == 0 && current != null)
            {
                _settings.LockPinHash = "";
                QueueSave();
                ShowToast("Browser lock removed");
                win.Close();
                return;
            }
            if (p.Length < 4 || p.Length > 12 || !p.All(char.IsDigit)) { msg.Text = "Use 4 to 12 digits."; return; }
            if (p != pin2.Password) { msg.Text = "The two PINs do not match."; return; }
            _settings.LockPinHash = HashPin(p);
            QueueSave();
            ShowToast("PIN set: Lemnis asks for it at startup");
            win.Close();
        };
        win.Loaded += (_, _) => (current ?? pin1).Focus();
        win.ShowDialog();
    }

    partial void AddMoreSettingsRowsLater()
    {
        AddRow("Privacy", "lock", "Browser lock", "\uE72E", "\uE72E",
            "Browser PIN", "Ask for a PIN when Lemnis starts (and after being idle, below)",
            PinSettingControl(), extraWords: "pin lock password protect startup lock screen");
        string cur = _settings.LockAfterIdleMinutes <= 0 ? "Never" : _settings.LockAfterIdleMinutes + " minutes";
        AddRow("Privacy", "lock", "Browser lock", "\uE72E", "\uE916",
            "Lock when the PC is idle", "Needs a PIN. Counts time without keyboard or mouse input",
            SettingCombo(IdleLockChoices, cur, v => _settings.LockAfterIdleMinutes = v == "Never" ? 0 : int.Parse(v.Split(' ')[0])),
            extraWords: "idle lock away timeout minutes pin");
        AddMoreSettingsRowsLater2();
    }

    partial void AddMoreSettingsRowsLater2();
}

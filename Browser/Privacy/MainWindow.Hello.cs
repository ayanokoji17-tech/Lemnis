using System.Windows;
using System.Windows.Controls;
#if QB_HELLO
using Windows.Security.Credentials.UI;
#endif

namespace Lemnis;

// Windows Hello (0.14.110, queue 7 / old queue 6 item 67). UNVERIFIED: written without a Windows machine, never built or run.
// Windows Hello now only unlocks the browser-lock screen. Passkeys are handled by WebView2 itself.
public partial class MainWindow
{
    /// <summary>true = verified, false = refused or cancelled, null = Windows Hello is not available (or not compiled in).</summary>
    private async Task<bool?> HelloVerifyAsync(string message)
    {
#if QB_HELLO
        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            if (availability != UserConsentVerifierAvailability.Available) return null;
            var result = await UserConsentVerifier.RequestVerificationAsync(message);
            return result == UserConsentVerificationResult.Verified;
        }
        catch { return null; }
#else
        await Task.CompletedTask;
        return null;
#endif
    }

    /// <summary>Adds the Hello button to the lock screen (called from LockBrowser). onOk closes the lock screen.</summary>
    private void AddHelloUnlockButton(StackPanel stack, Action onOk)
    {
        if (!_settings.UnlockWithHello) return;
        var b = MakeDialogButton("Unlock with Windows Hello");
        b.Width = 220;
        b.Margin = new Thickness(0, 8, 0, 0);
        b.Click += async (_, _) =>
        {
            bool? r = await HelloVerifyAsync("Unlock Lemnis");
            if (r == true) onOk();
            else b.Content = r == null ? "Windows Hello is not available" : "Not verified. Try again";
        };
        stack.Children.Insert(Math.Max(0, stack.Children.Count - 1), b);   // above "Close Lemnis"
    }

    private void AddWindowsHelloSettingsRows()
    {
        AddRow("Privacy", "hello", "Windows Hello", "\uE928", "\uE928",
            "Unlock the browser with Windows Hello", "The lock screen (Browser lock PIN) also offers a Windows Hello button",
            SettingCheck(() => _settings.UnlockWithHello, v => _settings.UnlockWithHello = v),
            extraWords: "windows hello fingerprint face lock screen unlock biometric");
    }
}

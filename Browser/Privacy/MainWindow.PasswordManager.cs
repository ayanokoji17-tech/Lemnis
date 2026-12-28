using System.IO;
using System.Windows;

namespace Lemnis;

// Password manager choice (0.14.121). Lemnis never captures, stores or fills passwords. Nothing is installed without a pick.
public partial class MainWindow
{
    private bool _setupKeeperOnly;
    private bool _removeAutoProton;   // older versions installed Proton Pass without asking

    private static bool HasExtension(string id) => ExtensionStore.Load().Any(r => r.Id == id);

    private void PrepareKeeperStep()
    {
        bool proton = HasExtension(ExtensionStore.ProtonPassId);
        _removeAutoProton = !_settings.PasswordManagerChosen && _settings.SetupCompleted && proton;
        KeeperProton.IsChecked = proton;
        KeeperBitwarden.IsChecked = HasExtension(ExtensionStore.BitwardenId);
        KeeperOnePassword.IsChecked = HasExtension(ExtensionStore.OnePasswordId);
        KeeperNone.IsChecked = KeeperProton.IsChecked != true && KeeperBitwarden.IsChecked != true && KeeperOnePassword.IsChecked != true;

        var notes = new List<string>();
        if (_removeAutoProton) notes.Add("An earlier version added Proton Pass automatically. If you pick something else and press Done, it is removed.");
        string oldVault = Path.Combine(BrowserSettings.DataDir, "passwords.dat");
        if (File.Exists(oldVault))
            notes.Add("This version cannot read passwords saved in the old Vault. The encrypted file is still at " + oldVault + ". To get them out, run version 0.14.120, export to CSV, then import into your password manager.");
        KeeperNote.Text = string.Join("\n\n", notes);
    }

    private void ApplyKeeperChoice()
    {
        string id = KeeperBitwarden.IsChecked == true ? ExtensionStore.BitwardenId
            : KeeperProton.IsChecked == true ? ExtensionStore.ProtonPassId
            : KeeperOnePassword.IsChecked == true ? ExtensionStore.OnePasswordId : "";
        bool removeProton = _removeAutoProton && id != ExtensionStore.ProtonPassId;
        _removeAutoProton = false;
        _settings.PasswordManagerChosen = true;
        _settings.PendingPasswordManagerId = id;
        QueueSave();
        _ = SwitchKeeperAsync(removeProton);
    }

    private async Task SwitchKeeperAsync(bool removeProton)
    {
        try
        {
            if (removeProton)
            {
                ExtensionStore.Remove(ExtensionStore.ProtonPassId);
                _settings.PinnedExtensions.Remove(ExtensionStore.ProtonPassId);
                await ResyncAllProfilesAsync();
                RefreshExtensionDock();
            }
            await InstallPendingPasswordManagerAsync();
        }
        catch (Exception ex) { ShowToast("Password manager: " + Trunc(ex.Message, 90)); }
    }

    /// <summary>Installs the pick if missing. Also runs at startup, so an offline first run is retried.</summary>
    private async Task InstallPendingPasswordManagerAsync()
    {
        string id = _settings.PendingPasswordManagerId;
        if (id.Length == 0) return;
        if (!HasExtension(id)) await InstallFromStorePageAsync(id, "chrome");
        if (!HasExtension(id)) return;
        if (!_settings.PinnedExtensions.Contains(id)) _settings.PinnedExtensions.Add(id);
        _settings.PendingPasswordManagerId = "";
        QueueSave();
        RefreshExtensionDock();
    }

    private void ConfirmKeeperChoice()
    {
        ApplyKeeperChoice();
        CloseKeeperChoice();
    }

    private void DismissKeeperChoice()
    {
        _settings.PasswordManagerChosen = true;
        QueueSave();
        CloseKeeperChoice();
    }

    private void CloseKeeperChoice()
    {
        _setupKeeperOnly = false;
        CloseOverlays();
        if (string.IsNullOrEmpty(_active?.Url)) ShowStartPage();
        PromptForNameIfNeeded();
    }
}

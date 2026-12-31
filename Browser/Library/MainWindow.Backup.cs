using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Lemnis;

// Local-only backup / restore / rollback.
// .lmbak contains settings.json, bookmarks.json, history.json and (if present) saved address-autofill data.
// Passwords and payment-card data are NOT included; Lemnis never stores them.
// With a passphrase the archive is AES-256-GCM encrypted with a PBKDF2-SHA256 (200k rounds) key.
// Without a passphrase it is a plain ZIP (warned in the UI). Address autofill stays tied to this Windows user
// in a plain ZIP because it is DPAPI-protected.
public partial class MainWindow
{
    private static bool SuppressExitSaveOnce;

    private static string? PromptSecret(string title, string prompt, bool allowEmpty)
    {
        var (bg, fg, _, subtle) = CurrentDialogColors();
        var win = new Window
        {
            Title = title,
            Width = 430,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = bg,
            Foreground = fg,
            ShowInTaskbar = false,
        };
        var col = new StackPanel { Margin = new Thickness(16) };
        col.Children.Add(new TextBlock { Text = prompt, Foreground = fg, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        var pass = new PasswordBox { Padding = new Thickness(6, 4, 6, 4) };
        col.Children.Add(pass);
        if (allowEmpty)
            col.Children.Add(new TextBlock { Text = "Leave empty for an unencrypted plain ZIP backup.", Foreground = subtle, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        string? result = null;
        var ok = MakeDialogButton("OK");
        ok.MinWidth = 80;
        ok.IsDefault = true;
        var cancel = MakeDialogButton("Cancel");
        cancel.MinWidth = 80;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        cancel.IsCancel = true;
        ok.Click += (_, _) =>
        {
            if (!allowEmpty && pass.Password.Length == 0) { pass.Focus(); return; }
            result = pass.Password;
            win.Close();
        };
        cancel.Click += (_, _) => win.Close();
        row.Children.Add(ok);
        row.Children.Add(cancel);
        col.Children.Add(row);
        win.Content = col;
        win.Loaded += (_, _) => pass.Focus();
        win.ShowDialog();
        return result;
    }

    private static (System.Windows.Media.Brush Bg, System.Windows.Media.Brush Fg, System.Windows.Media.Brush Card, System.Windows.Media.Brush Subtle) CurrentDialogColors()
    {
        var res = Application.Current.Resources;
        return ((System.Windows.Media.Brush)res["SurfaceBrush"], (System.Windows.Media.Brush)res["TextBrush"],
            (System.Windows.Media.Brush)res["ControlBrush"], (System.Windows.Media.Brush)res["SubtleBrush"]);
    }

    private static byte[] BuildBackupZipBytes(BrowserSettings settings, bool includePlainAutofill)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void AddText(string name, string text)
            {
                var e = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var s = e.Open();
                using var w = new StreamWriter(s, new UTF8Encoding(false));
                w.Write(text);
            }
            var opts = new JsonSerializerOptions { WriteIndented = true };
            AddText("manifest.json", JsonSerializer.Serialize(new
            {
                App = "Lemnis",
                Version = 1,
                CreatedUtc = DateTime.UtcNow,
                ContainsPasswords = false,
                ContainsPaymentCards = false,
                AutofillMode = includePlainAutofill ? "plain-json-addresses" : "dpapi-addresses",
            }, opts));
            AddText("settings.json", JsonSerializer.Serialize(settings, opts));
            AddText("bookmarks.json", JsonSerializer.Serialize(settings.Bookmarks, opts));
            AddText("history.json", JsonSerializer.Serialize(settings.History, opts));

            if (includePlainAutofill)
            {
                try
                {
                    var data = AutofillStore.Load();
                    if (data.Addresses.Count > 0)
                        AddText("autofill.json", JsonSerializer.Serialize(data, opts));
                }
                catch { }
            }
            else
            {
                try
                {
                    string af = Path.Combine(BrowserSettings.DataDir, "autofill.dat");
                    if (File.Exists(af))
                    {
                        var e = zip.CreateEntry("autofill.dat", CompressionLevel.Optimal);
                        using var es = e.Open();
                        using var fs = File.OpenRead(af);
                        fs.CopyTo(es);
                    }
                }
                catch { }
            }
        }
        return ms.ToArray();
    }

    private async Task<bool> ExportFullBackupAsync()
    {
        try
        {
            string? pass = PromptSecret("Backup passphrase",
                "Optional passphrase to encrypt the backup (AES-256-GCM). Recommended, especially before copying it to another PC.",
                allowEmpty: true);
            if (pass == null) return false;   // cancelled

            var zipBytes = BuildBackupZipBytes(_settings, includePlainAutofill: pass.Length > 0);
            byte[] output;
            if (pass.Length > 0)
            {
                byte[] salt = RandomNumberGenerator.GetBytes(16);
                byte[] nonce = RandomNumberGenerator.GetBytes(12);
                byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pass), salt, 200_000, HashAlgorithmName.SHA256, 32);
                try
                {
                    using var gcm = new AesGcm(key, 16);
                    byte[] cipher = new byte[zipBytes.Length];
                    byte[] tag = new byte[16];
                    byte[] header = new byte[34];
                    Encoding.ASCII.GetBytes("LMBK").CopyTo(header, 0);
                    header[4] = 1;   // format version
                    header[5] = 1;   // flags: encrypted
                    salt.CopyTo(header, 6);
                    nonce.CopyTo(header, 22);
                    gcm.Encrypt(nonce, zipBytes, cipher, tag, header);
                    output = new byte[header.Length + tag.Length + cipher.Length];
                    header.CopyTo(output, 0);
                    tag.CopyTo(output, header.Length);
                    cipher.CopyTo(output, header.Length + tag.Length);
                }
                finally { CryptographicOperations.ZeroMemory(key); }
            }
            else
            {
                var confirm = MessageBox.Show(this,
                    "You chose no passphrase. The .lmbak file will be an UNENCRYPTED ZIP that anyone with the file can read (settings, bookmarks and history).\n\nContinue?",
                    "Backup warning", MessageBoxButton.YesNo, MessageBoxImage.Warning);
                if (confirm != MessageBoxResult.Yes) return false;
                output = zipBytes;
            }

            var dlg = new SaveFileDialog
            {
                Title = "Save Lemnis backup",
                Filter = "Lemnis backup (*.lmbak)|*.lmbak",
                FileName = $"lemnis-backup-{DateTime.Now:yyyyMMdd-HHmm}.lmbak",
                AddExtension = true,
                DefaultExt = ".lmbak",
            };
            if (dlg.ShowDialog(this) != true) return false;
            await File.WriteAllBytesAsync(dlg.FileName, output);
            ShowToast("Backup saved: " + Path.GetFileName(dlg.FileName));
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Backup failed: " + ex.Message, "Lemnis backup", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private static byte[]? DecryptBackupBytes(byte[] file, string pass)
    {
        if (file.Length < 34 + 16 || Encoding.ASCII.GetString(file, 0, 4) != "LMBK") return null;
        if (file[4] != 1 || (file[5] & 1) == 0) return null;
        byte[] salt = file.AsSpan(6, 16).ToArray();
        byte[] nonce = file.AsSpan(22, 12).ToArray();
        byte[] header = file.AsSpan(0, 34).ToArray();
        byte[] tag = file.AsSpan(34, 16).ToArray();
        byte[] cipher = file.AsSpan(50).ToArray();
        byte[] plain = new byte[cipher.Length];
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pass), salt, 200_000, HashAlgorithmName.SHA256, 32);
        try
        {
            using var gcm = new AesGcm(key, 16);
            gcm.Decrypt(nonce, cipher, tag, plain, header);
            return plain;
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    private async Task<bool> RestoreFullBackupAsync()
    {
        try
        {
            var dlg = new OpenFileDialog
            {
                Title = "Restore Lemnis backup",
                Filter = "Lemnis backup (*.lmbak)|*.lmbak|ZIP archive (*.zip)|*.zip|All files (*.*)|*.*",
            };
            if (dlg.ShowDialog(this) != true) return false;
            string path = dlg.FileName;
            byte[] file = await File.ReadAllBytesAsync(path);
            bool encrypted = file.Length >= 4 && Encoding.ASCII.GetString(file, 0, 4) == "LMBK";
            byte[] zipBytes;
            if (encrypted)
            {
                string? pass = PromptSecret("Restore encrypted backup", "Enter the passphrase for this backup.", allowEmpty: false);
                if (pass == null) return false;
                byte[]? plain;
                try { plain = DecryptBackupBytes(file, pass); }
                catch (CryptographicException) { plain = null; }
                catch { plain = null; }
                if (plain == null)
                {
                    MessageBox.Show(this, "Wrong passphrase, or the backup file is damaged.", "Restore backup", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                zipBytes = plain;
            }
            else
            {
                if (file.Length < 4 || file[0] != 'P' || file[1] != 'K')
                {
                    MessageBox.Show(this, "This is not a Lemnis .lmbak backup.", "Restore backup", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return false;
                }
                zipBytes = file;
            }

            using var ms = new MemoryStream(zipBytes);
            using var zip = new ZipArchive(ms, ZipArchiveMode.Read);
            var manifest = zip.GetEntry("manifest.json");
            var settingsEntry = zip.GetEntry("settings.json");
            if (manifest == null || settingsEntry == null)
            {
                MessageBox.Show(this, "This .lmbak file is missing settings.json.", "Restore backup", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            string settingsJson;
            using (var sr = new StreamReader(settingsEntry.Open(), Encoding.UTF8)) settingsJson = await sr.ReadToEndAsync();
            BrowserSettings? restored;
            try { restored = JsonSerializer.Deserialize<BrowserSettings>(settingsJson); }
            catch { restored = null; }
            if (restored == null)
            {
                MessageBox.Show(this, "The backup's settings.json could not be read.", "Restore backup", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            restored.ExtraBrowserArguments = _settings.ExtraBrowserArguments;
            settingsJson = JsonSerializer.Serialize(restored);

            bool hasAutofill = zip.GetEntry("autofill.json") != null || zip.GetEntry("autofill.dat") != null;
            string details = "This will replace your current settings" + (hasAutofill ? ", bookmarks/history and saved address autofill" : ", bookmarks and history") +
                             " with the backup.\n\nPasswords and payment cards are not part of Lemnis backups. Advanced Chromium switches are kept from the current profile.\n\nThe app will restart to finish restoring.";
            if (MessageBox.Show(this, details, "Restore Lemnis backup", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return false;

            Directory.CreateDirectory(BrowserSettings.DataDir);
            // Keep a safety copy of the current settings first.
            try
            {
                string current = Path.Combine(BrowserSettings.DataDir, "settings.json");
                if (File.Exists(current))
                    File.Copy(current, Path.Combine(BrowserSettings.DataDir, "settings.before-restore.json"), true);
            }
            catch { }

            string settingsPath = Path.Combine(BrowserSettings.DataDir, "settings.json");
            string tmpSettings = settingsPath + ".restore.tmp";
            await File.WriteAllTextAsync(tmpSettings, settingsJson);
            File.Move(tmpSettings, settingsPath, true);

            var ajson = zip.GetEntry("autofill.json");
            if (ajson != null)
            {
                try
                {
                    using var sr = new StreamReader(ajson.Open(), Encoding.UTF8);
                    var data = JsonSerializer.Deserialize<AutofillData>(await sr.ReadToEndAsync());
                    if (data != null) AutofillStore.Save(data);
                }
                catch { }
            }
            else
            {
                var adat = zip.GetEntry("autofill.dat");
                if (adat != null)
                {
                    try
                    {
                        string dest = Path.Combine(BrowserSettings.DataDir, "autofill.dat");
                        using var es = adat.Open();
                        using var fs = File.Create(dest);
                        await es.CopyToAsync(fs);
                    }
                    catch { }
                }
            }

            SuppressExitSaveOnce = true;
            string? exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe) && File.Exists(exe))
                try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = AppContext.BaseDirectory }); } catch { }
            foreach (var w in AllWindows.ToList())
                try { w.Close(); } catch { }
            Application.Current?.Shutdown();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Restore failed: " + ex.Message, "Restore backup", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    private void RollbackToPreviousBuild()
    {
        try
        {
            string appDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            string current = Path.Combine(appDir, "Lemnis.exe");
            string previous = Path.Combine(appDir, "Lemnis.previous.exe");
            if (!File.Exists(previous))
            {
                MessageBox.Show(this,
                    "No previous build is saved next to Lemnis.exe (Lemnis.previous.exe was not found).\n\n" +
                    "A copy is created automatically by updates and by the Lemnis update installer. In a development build there may be no previous version.",
                    "Roll back update", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            if (!File.Exists(current))
            {
                MessageBox.Show(this, "Lemnis.exe was not found in:\n" + appDir, "Roll back update", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (MessageBox.Show(this,
                    "Close Lemnis, restore Lemnis.previous.exe as Lemnis.exe, and start it again?\n\nYour settings, bookmarks and history stay as they are. The current build is kept as Lemnis.rolledback.exe.",
                    "Roll back update", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            // Don't let a pending staged update overwrite the rollback on exit.
            try
            {
                if (Directory.Exists(StagedDir) && File.Exists(Path.Combine(StagedDir, ".version")))
                    File.Delete(Path.Combine(StagedDir, ".version"));
            }
            catch { }

            int pid = Environment.ProcessId;
            string script = Path.Combine(Path.GetTempPath(), $"lemnis-rollback-{Guid.NewGuid():N}.cmd");
            string exePath = Path.Combine(appDir, "Lemnis.exe");
            File.WriteAllText(script,
                "@echo off\r\n" +
                ":wait\r\n" +
                $"tasklist /FI \"PID eq {pid}\" 2>nul | find \"{pid}\" >nul\r\n" +
                "if not errorlevel 1 (timeout /t 1 >nul & goto wait)\r\n" +
                $"cd /d \"{appDir}\"\r\n" +
                "move /Y \"Lemnis.exe\" \"Lemnis.rolledback.exe\" >nul 2>&1\r\n" +
                "copy /Y \"Lemnis.previous.exe\" \"Lemnis.exe\" >nul\r\n" +
                $"start \"\" \"{exePath}\"\r\n" +
                "del \"%~f0\" >nul 2>&1\r\n");
            Process.Start(new ProcessStartInfo("cmd.exe", $"/c \"{script}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
                WorkingDirectory = appDir,
            });
            foreach (var w in AllWindows.ToList())
                try { w.Close(); } catch { }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not roll back: " + ex.Message, "Roll back update", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OpenBackupRestoreDialog()
    {
        var (bg, fg, card, subtle) = DialogColors();
        var win = new Window
        {
            Title = "Backup, restore & rollback · Lemnis",
            Width = 520,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = bg,
            Foreground = fg,
            ShowInTaskbar = false,
        };
        var col = new StackPanel { Margin = new Thickness(20) };
        col.Children.Add(new TextBlock { Text = "Local backup & restore", FontSize = 16, FontWeight = FontWeights.SemiBold, Foreground = fg });
        col.Children.Add(new TextBlock
        {
            Text = "Everything here works offline on this PC. Backups never include passwords or payment-card data (Lemnis does not store them). " +
                   "An encrypted .lmbak also lets saved address autofill move to another PC; a plain ZIP keeps it tied to this Windows user.",
            FontSize = 11.5,
            Foreground = subtle,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 16),
        });

        Button BigButton(string title, string sub, Action onClick)
        {
            var b = new Button
            {
                Background = card,
                BorderBrush = subtle,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10),
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = title, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = fg });
            sp.Children.Add(new TextBlock { Text = sub, FontSize = 11, Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) });
            b.Content = sp;
            b.Click += (_, _) => { win.Close(); onClick(); };
            return b;
        }

        col.Children.Add(BigButton("Create backup (.lmbak)…", "Saves settings, bookmarks, history and address autofill. Optional passphrase = AES-256-GCM encryption.", () => _ = ExportFullBackupAsync()));
        col.Children.Add(BigButton("Restore from backup…", "Reads a .lmbak file and restarts Lemnis with the restored data.", () => _ = RestoreFullBackupAsync()));
        col.Children.Add(BigButton("Roll back to previous build", "Only available when Lemnis.previous.exe exists next to Lemnis.exe (saved automatically by updates).", RollbackToPreviousBuild));

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        var folderBtn = MakeDialogButton("Open data folder");
        folderBtn.Margin = new Thickness(0, 0, 8, 0);
        folderBtn.Click += (_, _) => { try { Process.Start(new ProcessStartInfo("explorer.exe", BrowserSettings.DataDir) { UseShellExecute = true }); } catch { } };
        var closeBtn = MakeDialogButton("Close");
        closeBtn.IsCancel = true;
        closeBtn.Click += (_, _) => win.Close();
        btnRow.Children.Add(folderBtn);
        btnRow.Children.Add(closeBtn);
        col.Children.Add(btnRow);
        win.Content = col;
        win.ShowDialog();
    }

    private void AddBackupSettingsRows()
    {
        AddRow("General", "backup", "Backup & restore", "\uE8B7", "\uE74E",
            "Keep rolling settings backups", "Stores the previous two versions of settings.json so a damaged file never loses your preferences",
            SettingCheck(() => _settings.AutoBackupSettings, v => _settings.AutoBackupSettings = v),
            extraWords: "backup settings restore corruption save json");

        var backupBtn = MakeDialogButton("Open…");
        backupBtn.Click += (_, _) => OpenBackupRestoreDialog();
        AddRow("General", "backup", "Backup & restore", "\uE8B7", "\uE896",
            "Backup, restore & rollback", "Create an encrypted .lmbak backup (settings, bookmarks, history, addresses — never passwords or cards), restore it, or roll back to Lemnis.previous.exe",
            backupBtn, extraWords: "backup restore rollback previous version update export import lmbak");

        AddRow("General", "backup", "Backup & restore", "\uE8B7", "\uE7A7",
            "Full backup shortcut", "Same as >backup in the address bar / command palette",
            new TextBlock { Text = ">backup   >restore   >rollback", FontFamily = new System.Windows.Media.FontFamily("Consolas"), FontSize = 11.5, Foreground = (System.Windows.Media.Brush)Application.Current.Resources["SubtleBrush"], VerticalAlignment = VerticalAlignment.Center },
            extraWords: "command backup restore rollback");
    }
}

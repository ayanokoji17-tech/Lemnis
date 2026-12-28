using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

// Autofill manager (0.14.70): saved addresses, filled into the current page from a panel.
// Page menu "Autofill (addresses)…", >autofill, Settings > Browsing > Autofill. Everything lives in ONE file
// (autofill.dat in the profile folder) that is encrypted with Windows DPAPI for the current user.
// Payment cards are deliberately not stored (removed in 0.14.122).
public class AddressEntry
{
    public string Label { get; set; } = "";
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Street { get; set; } = "";
    public string City { get; set; } = "";
    public string State { get; set; } = "";
    public string Zip { get; set; } = "";
    public string Country { get; set; } = "";
}

public class AutofillData
{
    public List<AddressEntry> Addresses { get; set; } = new();
}

public static class AutofillStore
{
    private static string FilePath => Path.Combine(BrowserSettings.DataDir, "autofill.dat");

    public static AutofillData Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new AutofillData();
            byte[] raw = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<AutofillData>(raw) ?? new AutofillData();
        }
        catch { return new AutofillData(); }
    }

    /// <summary>Older versions stored payment cards: rewrite the file without them.</summary>
    public static void PurgeCards()
    {
        try
        {
            if (!File.Exists(FilePath)) return;
            byte[] raw = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.TryGetProperty("Cards", out _))
                Save(JsonSerializer.Deserialize<AutofillData>(raw) ?? new AutofillData());
        }
        catch { /* unreadable file: retried next start */ }
    }

    public static void Save(AutofillData data)
    {
        Directory.CreateDirectory(BrowserSettings.DataDir);
        byte[] raw = JsonSerializer.SerializeToUtf8Bytes(data);
        File.WriteAllBytes(FilePath, ProtectedData.Protect(raw, null, DataProtectionScope.CurrentUser));
    }
}

public partial class MainWindow
{
    private const string AutofillScript = """
(function (map) {
  function setv(el, v) {
    if (!el || v == null || v === '') return false;
    if (el.tagName === 'SELECT') {
      var done = false, lv = String(v).toLowerCase();
      for (var i = 0; i < el.options.length; i++) {
        var o = el.options[i];
        if (o.value.toLowerCase() === lv || o.text.toLowerCase() === lv || (lv.length === 4 && o.value === lv.slice(2))) { el.selectedIndex = i; done = true; break; }
      }
      if (!done) return false;
    } else {
      var proto = el.tagName === 'TEXTAREA' ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
      Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, v);
    }
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
    return true;
  }
  var n = 0, used = [];
  var els = document.querySelectorAll('input,select,textarea');
  for (var k = 0; k < els.length; k++) {
    var el = els[k], t = (el.type || '').toLowerCase();
    if (el.disabled || el.readOnly || ['hidden', 'password', 'submit', 'button', 'checkbox', 'radio', 'file', 'image'].indexOf(t) >= 0) continue;
    var key = [el.autocomplete, el.name, el.id, el.placeholder, el.getAttribute('aria-label')].join(' ').toLowerCase();
    if (/cvc|cvv|csc|security.?code/.test(key)) continue;
    for (var i = 0; i < map.length; i++) {
      if (used.indexOf(i) >= 0 && !map[i][2]) continue;
      if (new RegExp(map[i][0]).test(key)) { if (setv(el, map[i][1])) { n++; used.push(i); } break; }
    }
  }
  return n;
})(__MAP__)
""";

    private AutofillData _autofill = new();
    private bool _autofillLoaded;

    private AutofillData Autofill()
    {
        if (!_autofillLoaded) { _autofill = AutofillStore.Load(); _autofillLoaded = true; }
        return _autofill;
    }

    /// <summary>Small form: one text box per label. Returns the values, or null when cancelled.</summary>
    private string[]? ShowFormDialog(string title, string[] labels, string[] values)
    {
        var (bg, fg, _, subtle) = DialogColors();
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(new TextBlock { Text = title, Foreground = fg, FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        var boxes = new List<TextBox>();
        for (int i = 0; i < labels.Length; i++)
        {
            panel.Children.Add(new TextBlock { Text = labels[i], Foreground = subtle, Margin = new Thickness(0, 0, 0, 2) });
            var tb = new TextBox { Text = i < values.Length ? values[i] : "", Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(0, 0, 0, 6) };
            boxes.Add(tb);
            panel.Children.Add(tb);
        }
        var ok = MakeDialogButton("Save");
        ok.IsDefault = true;
        var cancel = MakeDialogButton("Cancel");
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 6, 0, 0);
        panel.Children.Add(ok);
        panel.Children.Add(cancel);
        var win = new Window
        {
            Title = title, Owner = this, Background = bg, Width = 380, SizeToContent = SizeToContent.Height, MaxHeight = 760,
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        bool saved = false;
        ok.Click += (_, _) => { saved = true; win.Close(); };
        win.Loaded += (_, _) => boxes[0].Focus();
        win.ShowDialog();
        return saved ? boxes.Select(b => b.Text.Trim()).ToArray() : null;
    }

    private bool EditAddress(AddressEntry a)
    {
        var v = ShowFormDialog("Address", new[] { "Label (e.g. Home)", "Full name", "Email", "Phone", "Street address", "City", "State / region", "Postal code", "Country" },
            new[] { a.Label, a.Name, a.Email, a.Phone, a.Street, a.City, a.State, a.Zip, a.Country });
        if (v is null) return false;
        (a.Label, a.Name, a.Email, a.Phone, a.Street, a.City, a.State, a.Zip, a.Country) = (v[0], v[1], v[2], v[3], v[4], v[5], v[6], v[7], v[8]);
        if (a.Label.Length == 0) a.Label = a.Name.Length > 0 ? a.Name : (a.Street.Length > 0 ? a.Street : "Address");
        return true;
    }

    private void OpenAutofillDialog()
    {
        var data = Autofill();
        var (bg, fg, card, subtle) = DialogColors();
        var head = new TextBlock { Text = "Autofill", Foreground = fg, FontSize = 15, FontWeight = FontWeights.SemiBold };
        var note = new TextBlock
        {
            Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 8),
            Text = "Saved addresses are encrypted for your Windows account. Pick one and press Fill to put it into the page you are on."
        };
        var list = new ListBox { Height = 190, Background = card, Foreground = fg, Margin = new Thickness(0, 0, 0, 8) };
        void Fill()
        {
            list.Items.Clear();
            foreach (var a in data.Addresses) list.Items.Add(new ListBoxItem { Content = "🏠  " + a.Label + (a.Street.Length > 0 ? "  ·  " + a.Street : ""), Tag = a, Foreground = fg });
        }
        Fill();
        var status = new TextBlock { Foreground = subtle, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
        var addAddr = MakeDialogButton("Add address…");
        var edit = MakeDialogButton("Edit selected…");
        var remove = MakeDialogButton("Remove selected");
        var fill = MakeDialogButton("Fill into the page");
        var close = MakeDialogButton("Close");
        close.IsCancel = true;
        foreach (var b in new[] { addAddr, edit, remove, fill }) b.Margin = new Thickness(0, 0, 0, 6);
        var panel = new StackPanel { Margin = new Thickness(16) };
        foreach (UIElement c in new UIElement[] { head, note, list, status, addAddr, edit, remove, fill, close }) panel.Children.Add(c);
        var win = new Window
        {
            Title = "Autofill", Owner = this, Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            Background = bg, Width = 420, SizeToContent = SizeToContent.Height, MaxHeight = 720, ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        void Persist()
        {
            try { AutofillStore.Save(data); } catch (Exception ex) { status.Text = "Could not save: " + ex.Message; }
            Fill();
        }
        object? Selected() => (list.SelectedItem as ListBoxItem)?.Tag;
        addAddr.Click += (_, _) => { var a = new AddressEntry(); if (EditAddress(a)) { data.Addresses.Add(a); Persist(); } };
        edit.Click += (_, _) =>
        {
            switch (Selected())
            {
                case AddressEntry a: EditAddress(a); Persist(); break;
                default: status.Text = "Select an entry first."; break;
            }
        };
        remove.Click += (_, _) =>
        {
            switch (Selected())
            {
                case AddressEntry a: data.Addresses.Remove(a); Persist(); break;
                default: status.Text = "Select an entry first."; break;
            }
        };
        fill.Click += async (_, _) =>
        {
            var sel = Selected();
            if (sel is null) { status.Text = "Select an entry first."; return; }
            win.Close();
            await FillAutofillAsync(sel);
        };
        close.Click += (_, _) => win.Close();
        win.ShowDialog();
    }

    private async Task FillAutofillAsync(object entry)
    {
        var core = _active?.View.CoreWebView2;
        if (core is null || string.IsNullOrEmpty(_active?.Url)) { ShowToast("Open a page with a form first"); return; }
        // [regex on "autocomplete name id placeholder aria-label", value, may be used again]
        var map = new List<object[]>();
        if (entry is AddressEntry a)
        {
            string first = a.Name, last = "";
            int sp = a.Name.IndexOf(' ');
            if (sp > 0) { first = a.Name.Substring(0, sp); last = a.Name.Substring(sp + 1).Trim(); }
            map.Add(new object[] { "email|e-mail", a.Email, false });
            map.Add(new object[] { "tel|phone|mobile", a.Phone, false });
            map.Add(new object[] { "postal|zip|postcode|pin.?code", a.Zip, false });
            map.Add(new object[] { "address-level1|state|province|region", a.State, false });
            map.Add(new object[] { "address-level2|city|town", a.City, false });
            map.Add(new object[] { "country", a.Country, false });
            map.Add(new object[] { "given-name|first.?name|fname", first, false });
            map.Add(new object[] { "family-name|last.?name|surname|lname", last, false });
            map.Add(new object[] { "street|address-line|addr|^(?!.*(user|login)).*address", a.Street, false });
            map.Add(new object[] { "^(?!.*(user|login|nick|company|card|cc-|first|last|file)).*name", a.Name, false });
        }
        else return;
        try
        {
            string res = await core.ExecuteScriptAsync(AutofillScript.Replace("__MAP__", JsonSerializer.Serialize(map)));
            int n = int.TryParse(res, out var k) ? k : 0;
            ShowToast(n > 0 ? $"Filled {n} fields" : "No matching fields found on this page (card forms inside frames cannot be filled)");
        }
        catch { ShowToast("Could not fill this page"); }
    }

    partial void AddMoreSettingsRowsLater13()
    {
        var open = MakeDialogButton("Manage…");
        open.Click += (_, _) => OpenAutofillDialog();
        AddRow("Browsing", "autofill", "Autofill", "\uE8C8", "\uE8C8",
            "Addresses", "Save addresses (encrypted) and fill them into pages",
            open, extraWords: "autofill address fill form shipping");
        AddMoreSettingsRowsLater14();
    }

    partial void AddMoreSettingsRowsLater14();
}

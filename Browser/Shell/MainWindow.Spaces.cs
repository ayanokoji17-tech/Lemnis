using System.Windows.Media.Imaging;
using System.IO;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

public partial class MainWindow
{
    // ---------------------------------------------------------------- spaces

    private SpaceInfo? _editingSpace;
    private static readonly string[] SpacePalette = { "#DFE8F5", "#F3E0E3", "#DCEFDF", "#EFE3C4", "#E6DCF4", "#E9E7E2" };

    private bool _snapTheme;   // true while switching Space: the shell colour changes at once instead of fading from the old Space's colour (that fade looked like the old Space flickering in)

    private async Task SwitchSpaceAsync(SpaceInfo space, int slideDirection = 0)
    {
        int oldIdx = _current != null ? _spaces.IndexOf(_current) : -1;
        int newIdx = _spaces.IndexOf(space);
        if (slideDirection == 0 && oldIdx >= 0 && newIdx >= 0 && oldIdx != newIdx)
            slideDirection = newIdx > oldIdx ? 1 : -1;

        SyncPinsToCurrentSpace();   // keep the Space we are leaving as it is
        _snapTheme = true;
        _current = space;
        ShowPinsOfSpace(space);   // the pin lists now show this Space's own pins
        LoadSpaceTheme(space);   // MainWindow.SpaceThemes.cs: each Space keeps its own theme
        _settings.ActiveSpace = space.Name;

        _syncingSelection = true;
        SpaceList.SelectedItem = space;
        HorizontalSpaceCombo.SelectedItem = space;
        TabList.ItemsSource = space.Tabs;
        TopTabList.ItemsSource = space.Tabs;
        IconTabList.ItemsSource = space.Tabs;
        _syncingSelection = false;

        UpdateSpaceVisuals();
        _snapTheme = false;

        if (_ready && slideDirection != 0)
            AnimatePopIn(TabsSlideContainer, slideY: 0, slideX: slideDirection * 24, ms: 190, fromOpacity: 0.7);

        if (space.Tabs.Count == 0 && _settings.ContinueWhereLeftOff && space.SavedTabs.Count > 0)
        {
            // "Continue where I left off": recreate the saved tabs; pages only load when you open each tab (low RAM)
            foreach (var st in space.SavedTabs.ToList())
            {
                var rt = new BrowserTab(st.Url, space.Name);
                if (!string.IsNullOrWhiteSpace(st.Title)) rt.Title = st.Title;
                rt.GroupName = st.GroupName ?? ""; rt.GroupColor = st.GroupColor ?? ""; rt.GroupCollapsed = st.GroupCollapsed;
                space.Tabs.Add(rt);
            }
            space.SavedTabs = new();
        }
        if (space.Tabs.Count == 0)
        {
            await AddTabAsync(null, space.Name, true);
        }
        else
        {
            int idx = Math.Clamp(space.ActiveIndex, 0, space.Tabs.Count - 1);
            await ActivateTabAsync(space.Tabs[idx]);
        }
        QueueSave();
    }

    private void UpdateSpaceVisuals()
    {
        SpaceStripe.Background = _current?.AccentBrush ?? (Brush)FindResource("AccentBrush");
        SpaceHeaderName.Text = _current?.Name ?? "Space";
        SpaceHeaderDot.Fill = _current?.AccentBrush ?? (Brush)FindResource("AccentBrush");
        SpacePopoverTitle.Text = _current != null ? $"{_current.Name} colour" : "Space colour";
        ApplyTheme();
        UpdateToolbarState();
    }

    private void ToggleSpaceColorPopover()
    {
        SpaceEditPopover.Visibility = Visibility.Collapsed;
        SpacePopoverTitle.Text = _current != null ? $"{_current.Name} colour" : "Space colour";
        if (SpaceColorPopover.Visibility == Visibility.Visible)
        {
            SpaceColorPopover.Visibility = Visibility.Collapsed;
        }
        else
        {
            SpaceColorPopover.Visibility = Visibility.Visible;
            AnimatePopIn(SpaceColorPopover, slideY: 10, slideX: 0, ms: 160);
        }
    }

    private void OpenSpaceEditPopover(SpaceInfo? space)
    {
        SpaceColorPopover.Visibility = Visibility.Collapsed;
        _editingSpace = space;
        if (space is null)
        {
            SpaceEditTitle.Text = "New Space";
            SpaceEditSaveBtn.Content = "Create";
            SpaceNameEditBox.Text = $"Space {_spaces.Count + 1}";
        }
        else
        {
            SpaceEditTitle.Text = $"Rename {space.Name}";
            SpaceEditSaveBtn.Content = "Save";
            SpaceNameEditBox.Text = space.Name;
        }
        SpaceEditPopover.Visibility = Visibility.Visible;
        AnimatePopIn(SpaceEditPopover, slideY: 10, slideX: 0, ms: 160);
        FocusLater(SpaceNameEditBox);
        Dispatcher.BeginInvoke(() => SpaceNameEditBox.SelectAll(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private async Task CommitSpaceEditAsync()
    {
        string name = SpaceNameEditBox.Text.Trim();
        if (string.IsNullOrEmpty(name)) return;
        SpaceEditPopover.Visibility = Visibility.Collapsed;

        if (_editingSpace is null)
        {
            string hex = SpacePalette[_spaces.Count % SpacePalette.Length];
            var newSpace = new SpaceInfo { Name = name, ColorHex = hex };
            _spaces.Add(newSpace);
            CloseOverlays();
            await SwitchSpaceAsync(newSpace, 1);
            ShowToast($"Created Space \"{name}\"");
        }
        else
        {
            _editingSpace.Name = name;
            if (_editingSpace == _current)
            {
                _settings.ActiveSpace = name;
                UpdateSpaceVisuals();
            }
            QueueSave();
        }
    }

    private void SpaceContextRename_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SpaceInfo sp)
            OpenSpaceEditPopover(sp);
    }

    private async void SpaceContextColor_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SpaceInfo sp)
        {
            if (sp != _current) await SwitchSpaceAsync(sp);
            SpaceColorPopover.Visibility = Visibility.Visible;
            AnimatePopIn(SpaceColorPopover, slideY: 10, slideX: 0, ms: 160);
        }
    }

    private async void SpaceContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not SpaceInfo sp) return;
        if (_spaces.Count <= 1)
        {
            ShowToast("At least one Space is required");
            return;
        }

        int idx = _spaces.IndexOf(sp);
        foreach (var t in sp.Tabs.ToList())
        {
            if (t == _mediaTab) OnMediaTabClosed();
            PrimaryHost.Children.Remove(t.View);
            t.Closed = true; KillView(t.View);
        }
        _spaces.Remove(sp);

        if (_current == sp)
        {
            var next = _spaces[Math.Clamp(idx, 0, _spaces.Count - 1)];
            await SwitchSpaceAsync(next, -1);
        }
        QueueSave();
    }

    private void SpaceSwatch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string hex || _current is null) return;
        _current.ColorHex = hex;
        _settings.TintWindowWithSpace = true;

        bool isDarkSwatch = string.Equals(hex, "#23252A", StringComparison.OrdinalIgnoreCase);
        _loadingUi = true;
        if (isDarkSwatch)
        {
            _settings.ThemePreset = "Search Dark";
            _settings.PrimaryColor = "#1C1C1C";
            _settings.SecondaryColor = "#23252A";
            _settings.AccentColor = "#F2F2F2";
            _settings.UseGradient = false;
        }
        else if (Luma(ParseColor(_settings.PrimaryColor, Colors.White)) <= 0.55)
        {
            _settings.ThemePreset = "Search Light";
            _settings.PrimaryColor = "#FFFFFF";
            _settings.SecondaryColor = hex;
            _settings.AccentColor = "#171717";
            _settings.UseGradient = false;
        }
        else
        {
            _settings.SecondaryColor = hex;
        }
        TintWindowWithSpaceCheck.IsChecked = true;
        ThemePresetCombo.SelectedItem = _settings.ThemePreset;
        PrimaryColorBox.Text = _settings.PrimaryColor;
        SecondaryColorBox.Text = _settings.SecondaryColor;
        AccentColorBox.Text = _settings.AccentColor;
        TextColorBox.Text = _settings.TextColor;
        UseGradientCheck.IsChecked = _settings.UseGradient;
        _loadingUi = false;

        SpaceColorPopover.Visibility = Visibility.Collapsed;
        ApplyTheme();
        QueueSave();
    }
}

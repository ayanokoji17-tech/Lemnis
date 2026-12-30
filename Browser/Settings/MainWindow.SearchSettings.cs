using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Lemnis;

// Settings laid out like Search (Sources/Search/Settings.swift & SettingsIndex.swift):
// 196px tinted rail with "Settings" + "Find a setting" search field + 3 section blocks;
// 720x540 card with icon+title header, circular close button, GroupBlock -> Card -> SettingRow
// with 26x26 icon tile, optional (i) info toggle, 1-line detail, and right/wide control.
// Existing XAML controls are moved (not copied), so their handlers keep working.
public partial class MainWindow
{
    private sealed record SettingsPageDef(string Name, string Glyph, int Block);

    private sealed record SettingsGroupDef(string Id, string Page, string Title, string Glyph);

    private sealed record SettingsRowEntry(
        string Page,
        string GroupId,
        string GroupTitle,
        string GroupGlyph,
        FrameworkElement Row,
        string SearchText,
        bool Advanced);

    private static readonly SettingsPageDef[] SearchSettingsPages =
    {
        new("General", "\uE713", 0),
        new("Appearance", "\uE790", 0),
        new("Themes", "\uE91B", 0),
        new("Tabs", "\uE737", 0),
        new("Browsing", "\uE774", 0),
        new("Spaces & Pins", "\uE81E", 0),
        new("Card", "\uE77B", 0),
        new("Passwords", "\uE8D7", 1),
        new("Privacy", "\uEA18", 1),
        new("History", "\uE81C", 1),
        new("Extensions", "\uEA86", 1),
        new("Keyboard & Mouse", "\uE765", 1),
        new("About", "\uE946", 2),
    };

    private readonly List<SettingsRowEntry> _settingsRows = new();
    private readonly List<Action> _settingsControlRefreshers = new();
    private readonly Dictionary<string, Border> _railButtons = new();
    private readonly Dictionary<string, TextBlock> _railCounts = new();
    private readonly Dictionary<string, TextBlock> _railLabels = new();
    private readonly Dictionary<string, TextBlock> _railIcons = new();
    private readonly HashSet<string> _advancedOpen = new();
    private TextBox? _settingsSearch;
    private TextBlock? _settingsSearchHint;
    private Button? _settingsSearchClear;
    private TextBlock? _settingsHeaderIcon;
    private TextBlock? _settingsHeaderTitle;
    private StackPanel? _settingsPageHost;
    private ScrollViewer? _settingsScroll;
    private string _activeSettingsPage = "General";
    private bool _settingsBuilt;
    private bool _refreshingSettingsControls;

    private void RefreshSettingsControlValues()
    {
        _refreshingSettingsControls = true;
        try
        {
            foreach (var refresh in _settingsControlRefreshers.ToArray()) refresh();
        }
        finally { _refreshingSettingsControls = false; }
    }

    private void BuildSearchSettings()
    {
        if (_settingsBuilt || SettingsOverlay.Child is not Border card) return;
        if (SettingsGeneralSection.Parent is not Panel oldContentHost || NavGeneralRadio.Parent is not Panel) return;
        _settingsBuilt = true;

        // Card geometry matching Settings.swift: 720 x 540, CornerRadius 16, subtle border + shadow
        card.Width = 720;
        card.Height = 540;
        card.MaxWidth = 720;
        card.MaxHeight = 540;
        card.CornerRadius = new CornerRadius(16);
        card.Padding = new Thickness(0);
        card.BorderThickness = new Thickness(1);
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");
        card.Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 10, Opacity = 0.16, Color = Colors.Black };

        // Detach the 6 legacy StackPanels from their ScrollViewer host and collapse them
        foreach (var legacy in new[] { SettingsGeneralSection, SettingsAppearanceSection, SettingsPrivacySection, SettingsLayoutSection, SettingsCssSection, SettingsHistorySection })
            legacy.Visibility = Visibility.Collapsed;

        // Grab & detach every named container/control we will re-host into Search-style SettingRows
        var colorGrid = DetachAndReturn(LogicalTreeHelper.GetParent(LogicalTreeHelper.GetParent(PrimaryColorBox)) as FrameworkElement);
        var wheelCard = DetachAndReturn(LogicalTreeHelper.GetParent(LogicalTreeHelper.GetParent(ColorWheelImage)) as FrameworkElement);
        var cssEditorBorder = DetachAndReturn(LogicalTreeHelper.GetParent(CssEditorBox) as FrameworkElement);
        var cssButtonsWrap = DetachAndReturn(LogicalTreeHelper.GetParent(CssSaveBtn) as FrameworkElement);
        var folderInputGrid = DetachAndReturn(LogicalTreeHelper.GetParent(FolderNameBox) as FrameworkElement);
        var importWrap = DetachAndReturn(LogicalTreeHelper.GetParent(ImportChromeBtn) as FrameworkElement);

        // Build the new 2-column root inside card
        var rootGrid = new Grid();
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(196) });
        rootGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // --- LEFT RAIL ---
        var railBorder = new Border
        {
            Padding = new Thickness(8),
            BorderThickness = new Thickness(0, 0, 1, 0),
        };
        railBorder.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        railBorder.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

        var railStack = new StackPanel();
        railStack.Children.Add(new TextBlock
        {
            Text = "Settings",
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 8, 10, 10)
        });

        // Search field ("Find a setting" + Ctrl+F hint + clear button)
        var searchBoxBorder = new Border
        {
            Height = 28,
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(9, 0, 7, 0),
            Margin = new Thickness(2, 0, 2, 10)
        };
        searchBoxBorder.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        searchBoxBorder.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

        var searchGrid = new Grid();
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var magIcon = MakeGlyph("\uE721", 11);
        magIcon.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        magIcon.VerticalAlignment = VerticalAlignment.Center;
        magIcon.Margin = new Thickness(0, 0, 7, 0);
        Grid.SetColumn(magIcon, 0);
        searchGrid.Children.Add(magIcon);

        var searchInputHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        _settingsSearchHint = new TextBlock
        {
            Text = "Find a setting",
            FontSize = 12,
            Opacity = 0.8,
            IsHitTestVisible = false,
            VerticalAlignment = VerticalAlignment.Center
        };
        _settingsSearchHint.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");

        _settingsSearch = new TextBox
        {
            FontSize = 12.5,
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Padding = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Find a setting (Ctrl+F)"
        };
        _settingsSearch.SetResourceReference(TextBox.ForegroundProperty, "TextBrush");
        _settingsSearch.SetResourceReference(TextBox.CaretBrushProperty, "TextBrush");
        searchInputHost.Children.Add(_settingsSearchHint);
        searchInputHost.Children.Add(_settingsSearch);
        Grid.SetColumn(searchInputHost, 1);
        searchGrid.Children.Add(searchInputHost);

        var kbdHint = new TextBlock
        {
            Text = "Ctrl+F",
            FontSize = 10,
            Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 0, 0),
            IsHitTestVisible = false
        };
        kbdHint.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");

        _settingsSearchClear = new Button
        {
            Content = "\uE711",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 9.5,
            Width = 18,
            Height = 18,
            Padding = new Thickness(0),
            BorderThickness = new Thickness(0),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
            VerticalAlignment = VerticalAlignment.Center
        };
        _settingsSearchClear.SetResourceReference(Button.ForegroundProperty, "SubtleBrush");
        _settingsSearchClear.Click += (_, _) => { if (_settingsSearch != null) { _settingsSearch.Text = ""; _settingsSearch.Focus(); } };

        var rightAccessory = new Grid();
        rightAccessory.Children.Add(kbdHint);
        rightAccessory.Children.Add(_settingsSearchClear);
        Grid.SetColumn(rightAccessory, 2);
        searchGrid.Children.Add(rightAccessory);
        searchBoxBorder.Child = searchGrid;
        railStack.Children.Add(searchBoxBorder);

        // 3 section blocks separated by 1px hairlines
        int lastBlock = 0;
        foreach (var p in SearchSettingsPages)
        {
            if (p.Block != lastBlock)
            {
                lastBlock = p.Block;
                var sep = new Border { Height = 1, Margin = new Thickness(10, 7, 10, 7) };
                sep.SetResourceReference(Border.BackgroundProperty, "BorderSubtleBrush");
                railStack.Children.Add(sep);
            }
            railStack.Children.Add(BuildRailRow(p));
        }

        railBorder.Child = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = railStack
        };
        Grid.SetColumn(railBorder, 0);
        rootGrid.Children.Add(railBorder);

        // --- RIGHT CONTENT ---
        var contentGrid = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        contentGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var headerRow = new DockPanel { Margin = new Thickness(24, 0, 20, 16) };
        var closeBtn = new Button
        {
            Content = "\uE711",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
            FontSize = 11,
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = "Done (Esc)",
            Style = (Style)FindResource("GhostButton")
        };
        closeBtn.Click += (_, _) => CloseOverlays();
        DockPanel.SetDock(closeBtn, Dock.Right);
        headerRow.Children.Add(closeBtn);

        var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _settingsHeaderIcon = MakeGlyph("\uE713", 15);
        _settingsHeaderIcon.Margin = new Thickness(0, 0, 10, 0);
        _settingsHeaderIcon.VerticalAlignment = VerticalAlignment.Center;
        _settingsHeaderTitle = new TextBlock
        {
            Text = "General",
            FontSize = 17,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleStack.Children.Add(_settingsHeaderIcon);
        titleStack.Children.Add(_settingsHeaderTitle);
        headerRow.Children.Add(titleStack);
        Grid.SetRow(headerRow, 0);
        contentGrid.Children.Add(headerRow);

        _settingsPageHost = new StackPanel { Margin = new Thickness(24, 0, 24, 24) };
        _settingsScroll = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = _settingsPageHost
        };
        Grid.SetRow(_settingsScroll, 1);
        contentGrid.Children.Add(_settingsScroll);

        Grid.SetColumn(contentGrid, 1);
        rootGrid.Children.Add(contentGrid);

        // Replace card content cleanly (legacy SettingsCloseButton remains wired in code-behind)
        card.Child = rootGrid;

        // Populate all 13 sections
        BuildAllSettingsRows(colorGrid, wheelCard, cssEditorBorder, cssButtonsWrap, folderInputGrid, importWrap);

        // Wire search + keyboard shortcuts
        _settingsSearch.TextChanged += (_, _) =>
        {
            bool hasText = !string.IsNullOrEmpty(_settingsSearch.Text);
            _settingsSearchHint.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            kbdHint.Visibility = hasText ? Visibility.Collapsed : Visibility.Visible;
            _settingsSearchClear.Visibility = hasText ? Visibility.Visible : Visibility.Collapsed;
            RenderSettingsContent();
        };
        _settingsSearch.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && !string.IsNullOrEmpty(_settingsSearch.Text))
            {
                _settingsSearch.Text = "";
                e.Handled = true;
            }
        };

        // Sync legacy radio triggers (e.g. >css command)
        NavCssRadio.Checked += (_, _) => { LoadCssSection(); SelectSettingsPage("Browsing"); };
        NavHistoryRadio.Checked += (_, _) => SelectSettingsPage("History");
        NavGeneralRadio.Checked += (_, _) => SelectSettingsPage("General");
        NavAppearanceRadio.Checked += (_, _) => SelectSettingsPage("Appearance");
        NavPrivacyRadio.Checked += (_, _) => SelectSettingsPage("Privacy");
        NavLayoutRadio.Checked += (_, _) => SelectSettingsPage("Tabs");

        SettingsOverlay.IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true && _settingsSearch != null)
                Dispatcher.BeginInvoke(() => _settingsSearch.Focus());
        };
        SettingsOverlay.MouseLeftButtonDown += (_, e) =>
        {
            if (_settingsBackdropOn && ReferenceEquals(e.OriginalSource, SettingsOverlay))
            {
                CloseOverlaysToPage();
                e.Handled = true;
            }
        };
        SettingsOverlay.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.F && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                _settingsSearch?.Focus();
                _settingsSearch?.SelectAll();
                e.Handled = true;
            }
        };

        SelectSettingsPage("General");
    }
}

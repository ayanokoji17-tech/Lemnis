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

    private Border BuildRailRow(SettingsPageDef page)
    {
        var row = new Border
        {
            Height = 30,
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 0, 10, 0),
            Margin = new Thickness(0, 1, 0, 1),
            Cursor = Cursors.Hand,
            Background = Brushes.Transparent
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(22) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = MakeGlyph(page.Glyph, 12);
        icon.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);

        var label = new TextBlock
        {
            Text = page.Name,
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);

        var countBadge = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(6, 1, 6, 1),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed
        };
        countBadge.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        var countText = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.Medium };
        countBadge.Child = countText;
        Grid.SetColumn(countBadge, 2);
        grid.Children.Add(countBadge);

        row.Child = grid;
        row.MouseEnter += (_, _) =>
        {
            if (_activeSettingsPage != page.Name || IsSearchingSettings())
                row.SetResourceReference(Border.BackgroundProperty, "ControlHoverBrush");
        };
        row.MouseLeave += (_, _) =>
        {
            if (_activeSettingsPage != page.Name || IsSearchingSettings())
                row.Background = Brushes.Transparent;
        };
        row.MouseLeftButtonUp += (_, _) =>
        {
            if (_settingsSearch != null && !string.IsNullOrEmpty(_settingsSearch.Text))
                _settingsSearch.Text = "";
            SelectSettingsPage(page.Name);
        };

        _railButtons[page.Name] = row;
        _railLabels[page.Name] = label;
        _railIcons[page.Name] = icon;
        _railCounts[page.Name] = countText;
        return row;
    }

    private void SelectSettingsPage(string pageName)
    {
        _activeSettingsPage = pageName;
        if (pageName == "Browsing") LoadCssSection();
        RenderSettingsContent();
        _settingsScroll?.ScrollToTop();
    }

    private bool IsSearchingSettings() =>
        _settingsSearch != null && !string.IsNullOrWhiteSpace(_settingsSearch.Text);

    private void RenderSettingsContent()
    {
        if (_settingsPageHost == null) return;
        _settingsPageHost.Children.Clear();

        string query = _settingsSearch?.Text.Trim() ?? "";
        bool searching = query.Length > 0;
        var terms = searching ? query.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();

        // Update rail visual state
        var matchCounts = new Dictionary<string, int>();
        if (searching)
        {
            foreach (var r in _settingsRows)
                if (terms.All(t => r.SearchText.Contains(t)))
                    matchCounts[r.Page] = matchCounts.GetValueOrDefault(r.Page) + 1;
        }

        foreach (var p in SearchSettingsPages)
        {
            bool active = !searching && p.Name == _activeSettingsPage;
            var btn = _railButtons[p.Name];
            var lbl = _railLabels[p.Name];
            var ico = _railIcons[p.Name];
            var cnt = _railCounts[p.Name];
            var badge = (Border)cnt.Parent;

            if (active)
            {
                btn.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
                lbl.FontWeight = FontWeights.Medium;
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                ico.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                btn.Opacity = 1.0;
            }
            else
            {
                btn.Background = Brushes.Transparent;
                lbl.FontWeight = FontWeights.Normal;
                lbl.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
                ico.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
                btn.Opacity = searching && matchCounts.GetValueOrDefault(p.Name) == 0 ? 0.4 : 1.0;
            }

            if (searching && matchCounts.TryGetValue(p.Name, out int c) && c > 0)
            {
                cnt.Text = c.ToString();
                badge.Visibility = Visibility.Visible;
            }
            else
            {
                badge.Visibility = Visibility.Collapsed;
            }
        }

        // Update header
        if (_settingsHeaderIcon != null && _settingsHeaderTitle != null)
        {
            if (searching)
            {
                _settingsHeaderIcon.Visibility = Visibility.Collapsed;
                _settingsHeaderTitle.Text = $"Settings matching \u201C{query}\u201D";
            }
            else
            {
                var def = SearchSettingsPages.FirstOrDefault(p => p.Name == _activeSettingsPage);
                _settingsHeaderIcon.Text = def?.Glyph ?? "\uE713";
                _settingsHeaderIcon.Visibility = Visibility.Visible;
                _settingsHeaderTitle.Text = _activeSettingsPage;
            }
        }

        if (searching)
        {
            var matched = _settingsRows.Where(r => terms.All(t => r.SearchText.Contains(t))).ToList();
            if (matched.Count == 0)
            {
                _settingsPageHost.Children.Add(WrapInCard(new[]
                {
                    new TextBlock
                    {
                        Text = "No setting called that. Try other words, like dark, tabs or video.",
                        FontSize = 12.5,
                        Margin = new Thickness(14, 14, 14, 14)
                    }.WithSubtle()
                }));
                return;
            }

            foreach (var grp in matched.GroupBy(r => (r.Page, r.GroupId, r.GroupTitle, r.GroupGlyph)))
            {
                var headerBtn = BuildSearchGroupBreadcrumb(grp.Key.Page, grp.Key.GroupTitle, grp.Key.GroupGlyph, grp.First().Advanced);
                var block = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
                block.Children.Add(headerBtn);
                block.Children.Add(WrapInCard(grp.Select(g => g.Row)));
                _settingsPageHost.Children.Add(block);
            }
            return;
        }

        // Normal section view
        var pageRows = _settingsRows.Where(r => r.Page == _activeSettingsPage).ToList();
        var normalRows = pageRows.Where(r => !r.Advanced).ToList();
        var advancedRows = pageRows.Where(r => r.Advanced).ToList();

        foreach (var grp in normalRows.GroupBy(r => (r.GroupId, r.GroupTitle, r.GroupGlyph)))
        {
            var block = new StackPanel { Margin = new Thickness(0, 0, 0, 20) };
            block.Children.Add(BuildGroupHeader(grp.Key.GroupTitle, grp.Key.GroupGlyph));
            block.Children.Add(WrapInCard(grp.Select(g => g.Row)));
            _settingsPageHost.Children.Add(block);
        }

        if (advancedRows.Count > 0)
        {
            bool open = _advancedOpen.Contains(_activeSettingsPage);
            var advToggle = new Button
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(2, 4, 8, 6),
                Cursor = Cursors.Hand,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            var advStack = new StackPanel { Orientation = Orientation.Horizontal };
            var chev = MakeGlyph(open ? "\uE70D" : "\uE76C", 9);
            chev.VerticalAlignment = VerticalAlignment.Center;
            chev.Margin = new Thickness(0, 0, 6, 0);
            chev.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
            var advTitle = new TextBlock
            {
                Text = $"ADVANCED  {advancedRows.Count}",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            advTitle.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
            advStack.Children.Add(chev);
            advStack.Children.Add(advTitle);
            advToggle.Content = advStack;
            advToggle.Click += (_, _) =>
            {
                if (_advancedOpen.Contains(_activeSettingsPage)) _advancedOpen.Remove(_activeSettingsPage);
                else _advancedOpen.Add(_activeSettingsPage);
                RenderSettingsContent();
            };

            _settingsPageHost.Children.Add(advToggle);
            if (open)
                _settingsPageHost.Children.Add(WrapInCard(advancedRows.Select(r => r.Row)));
        }
    }

    private Button BuildSearchGroupBreadcrumb(string page, string groupTitle, string glyph, bool isAdvanced)
    {
        var btn = new Button
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(2, 0, 4, 8),
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = $"Open {page} at {groupTitle}"
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var ico = MakeGlyph(glyph, 10.5);
        ico.Margin = new Thickness(0, 0, 6, 0);
        ico.VerticalAlignment = VerticalAlignment.Center;
        ico.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        var txt = new TextBlock
        {
            Text = $"{page.ToUpperInvariant()}  \u203A  {groupTitle.ToUpperInvariant()}",
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center
        };
        txt.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        var arrow = MakeGlyph("\uE72A", 9);
        arrow.Margin = new Thickness(6, 0, 0, 0);
        arrow.Opacity = 0.6;
        arrow.VerticalAlignment = VerticalAlignment.Center;
        arrow.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        sp.Children.Add(ico);
        sp.Children.Add(txt);
        sp.Children.Add(arrow);
        btn.Content = sp;
        btn.Click += (_, _) =>
        {
            if (_settingsSearch != null) _settingsSearch.Text = "";
            if (isAdvanced) _advancedOpen.Add(page);
            SelectSettingsPage(page);
        };
        return btn;
    }

    private static StackPanel BuildGroupHeader(string title, string glyph)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 8) };
        var ico = MakeGlyph(glyph, 10.5);
        ico.Margin = new Thickness(0, 0, 6, 0);
        ico.Opacity = 0.65;
        ico.VerticalAlignment = VerticalAlignment.Center;
        var txt = new TextBlock
        {
            Text = title.ToUpperInvariant(),
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Opacity = 0.65,
            VerticalAlignment = VerticalAlignment.Center
        };
        sp.Children.Add(ico);
        sp.Children.Add(txt);
        return sp;
    }

    private static Border WrapInCard(IEnumerable<UIElement> rows)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1)
        };
        card.SetResourceReference(Border.BackgroundProperty, "SurfaceBrush");
        card.SetResourceReference(Border.BorderBrushProperty, "BorderSubtleBrush");

        var stack = new StackPanel();
        bool first = true;
        foreach (var r in rows)
        {
            DetachParent(r);
            if (!first)
            {
                var rule = new Border { Height = 1 };
                rule.SetResourceReference(Border.BackgroundProperty, "BorderSubtleBrush");
                stack.Children.Add(rule);
            }
            stack.Children.Add(r);
            first = false;
        }
        card.Child = stack;
        return card;
    }

    private void AddRow(
        string page, string groupId, string groupTitle, string groupGlyph,
        string rowGlyph, string title, string detail,
        FrameworkElement control,
        string? more = null, bool wide = false, bool advanced = false, string extraWords = "")
    {
        DetachParent(control);

        if (control is CheckBox cb)
        {
            cb.Content = null;
            cb.Margin = new Thickness(0);
            cb.VerticalAlignment = VerticalAlignment.Center;
        }
        else if (control is TextBox tb && !wide)
        {
            tb.MinWidth = 175;
            tb.MaxWidth = 225;
            tb.Margin = new Thickness(0);
        }
        else if (control is ComboBox combo && !wide)
        {
            combo.MinWidth = 160;
            combo.MaxWidth = 220;
            combo.Margin = new Thickness(0);
        }
        else
        {
            control.Margin = new Thickness(0);
        }

        var container = new StackPanel { Margin = new Thickness(14, 10, 14, 10) };
        var topRow = new Grid();
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        if (!wide)
        {
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        // 26x26 soft icon tile
        var iconTile = new Border
        {
            Width = 26,
            Height = 26,
            CornerRadius = new CornerRadius(7),
            VerticalAlignment = VerticalAlignment.Center
        };
        iconTile.SetResourceReference(Border.BackgroundProperty, "ControlBrush");
        var g = MakeGlyph(rowGlyph, 12);
        g.Opacity = 0.8;
        g.HorizontalAlignment = HorizontalAlignment.Center;
        g.VerticalAlignment = VerticalAlignment.Center;
        iconTile.Child = g;
        Grid.SetColumn(iconTile, 0);
        topRow.Children.Add(iconTile);

        // Title + optional (i) + detail
        var textCol = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var titleLine = new StackPanel { Orientation = Orientation.Horizontal };
        titleLine.Children.Add(new TextBlock
        {
            Text = title,
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap
        });

        TextBlock? moreBlock = null;
        if (!string.IsNullOrWhiteSpace(more))
        {
            var infoBtn = new Button
            {
                Content = "\uE946",
                FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
                FontSize = 11,
                Width = 18,
                Height = 18,
                Margin = new Thickness(5, 0, 0, 0),
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = more,
                VerticalAlignment = VerticalAlignment.Center
            };
            infoBtn.SetResourceReference(Button.ForegroundProperty, "SubtleBrush");
            moreBlock = new TextBlock
            {
                Text = more,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed
            }.WithSubtle();
            infoBtn.Click += (_, _) =>
            {
                moreBlock.Visibility = moreBlock.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
            };
            titleLine.Children.Add(infoBtn);
        }

        textCol.Children.Add(titleLine);
        if (!string.IsNullOrWhiteSpace(detail))
        {
            textCol.Children.Add(new TextBlock
            {
                Text = detail,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            }.WithSubtle());
        }
        if (moreBlock != null) textCol.Children.Add(moreBlock);

        Grid.SetColumn(textCol, 2);
        topRow.Children.Add(textCol);

        if (!wide)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 4);
            topRow.Children.Add(control);
        }

        container.Children.Add(topRow);
        if (wide)
        {
            control.Margin = new Thickness(38, 10, 0, 0);
            container.Children.Add(control);
        }

        string searchText = $"{page} {groupTitle} {title} {detail} {more} {extraWords}".ToLowerInvariant();
        _settingsRows.Add(new SettingsRowEntry(page, groupId, groupTitle, groupGlyph, container, searchText, advanced));
    }

    private void BuildAllSettingsRows(
        FrameworkElement? colorGrid,
        FrameworkElement? wheelCard,
        FrameworkElement? cssEditorBorder,
        FrameworkElement? cssButtonsWrap,
        FrameworkElement? folderInputGrid,
        FrameworkElement? importWrap)
    {
        // 1. GENERAL
        AddRow("General", "browser", "Your browser", "\uE774", "\uE80F",
            "Default start / home URL", "Shown when a tab opens in Home mode",
            DefaultHomeUrlBox, extraWords: "startup home url");
        AddRow("General", "browser", "Your browser", "\uE774", "\uE737",
            "New tab opens", "Choose between the custom start page or Home URL",
            NewTabModeCombo, extraWords: "new tab startup");
        if (importWrap != null)
        {
            var importBox = new StackPanel();
            importBox.Children.Add(importWrap);
            DetachParent(ImportStatusText);
            ImportStatusText.Margin = new Thickness(0, 6, 0, 0);
            importBox.Children.Add(ImportStatusText);
            AddRow("General", "browser", "Your browser", "\uE774", "\uE896",
                "Bring things over", "Bookmarks, history and Spaces from another browser",
                importBox, more: "Import from Chrome, Edge, or an Arc export. Nothing leaves your PC.", wide: true, extraWords: "import chrome edge arc wizard");
        }
        var aboutBtn = MakeDialogButton("Open");
        aboutBtn.Click += (_, _) => OpenAboutWindow();
        AddRow("General", "browser", "Your browser", "\uE774", "\uE946",
            "About Lemnis", "Disclaimer, privacy note and third-party licences",
            aboutBtn, extraWords: "about privacy licence license notices disclaimer legal");
        AddDownloadSettingsRows();   // MainWindow.Downloads.cs
        var dlActions = new WrapPanel();
        DetachParent(SettingsExportMdButton);
        DetachParent(SettingsCapturePageButton);
        SettingsExportMdButton.Margin = new Thickness(0, 0, 8, 0);
        dlActions.Children.Add(SettingsExportMdButton);
        dlActions.Children.Add(SettingsCapturePageButton);
        AddRow("General", "downloads", "Downloads", "\uE896", "\uE8A5",
            "Page capture & Markdown", "Save the current page as Markdown or a PNG screenshot",
            dlActions, extraWords: "markdown export screenshot capture");

        // 2. APPEARANCE
        AddRow("Appearance", "theme", "Light and dark", "\uE790", "\uE790",
            "Theme preset", "Search Light, Search Dark, or a custom palette",
            ThemePresetCombo, extraWords: "appearance light dark theme");
        AddRow("Appearance", "window", "Window", "\uE737", "\uE771",
            "Tint window with active Space", "Applies the active Space colour to the window frame",
            TintWindowWithSpaceCheck, extraWords: "space colour tint");
        AddRow("Appearance", "window", "Window", "\uE737", "\uEF1F",
            "Glass (translucent Mica backdrop)", "Uses Windows 11 Mica translucency when supported",
            GlassWindowCheck, extraWords: "mica glass translucent");
        var physicsCheck = new CheckBox { IsChecked = _settings.TabPhysics };
        physicsCheck.Click += (_, _) =>
        {
            _settings.TabPhysics = physicsCheck.IsChecked == true;
            if (!_settings.TabPhysics) ReleaseTabFx();
            QueueSave();
        };
        AddRow("Appearance", "tablook", "Tabs", "\uE8A1", "\uE8D2",
            "Tab bounce and shine", "Tabs lean toward the pointer with a soft springy bounce and a light shine",
            physicsCheck, extraWords: "animation physics hover tilt bounce shine spring");
        AddRow("Appearance", "tablook", "Tabs", "\uE8A1", "\uE8D2",
            "Display favicons as monogram letters", "Shows a clean letter badge instead of site icons",
            UseLetterFaviconsCheck, extraWords: "favicon monogram letter");

        // 3. THEMES
        if (colorGrid != null)
        {
            AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
                "Theme colours (Hex)", "Primary, shell / gradient end, and accent colours",
                colorGrid, wide: true, extraWords: "color hex primary secondary accent");
        }
        AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
            "Theme gradient", "Tap + to add one to four colours. One tints the window, more blend into a gradient",
            BuildGradientEditor(compact: false), wide: true, extraWords: "gradient colours colors plus add zen dots tint");
        AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
            "Use smooth gradient background", "Blends primary and secondary colours across the start page",
            UseGradientCheck, extraWords: "gradient");
        if (wheelCard != null)
        {
            AddRow("Themes", "themes", "Home background", "\uE91B", "\uE790",
                "Colour wheel & gradient angle", "Pick any hue and adjust brightness or gradient angle",
                wheelCard, wide: true, extraWords: "wheel brightness angle");
        }
        var bgPanel = new StackPanel { Orientation = Orientation.Horizontal };
        DetachParent(SettingsChooseBgBtn);
        DetachParent(SettingsClearBgBtn);
        DetachParent(WallpaperInfoText);
        SettingsChooseBgBtn.Margin = new Thickness(0, 0, 8, 0);
        bgPanel.Children.Add(SettingsChooseBgBtn);
        bgPanel.Children.Add(SettingsClearBgBtn);
        var bgWrap = new StackPanel();
        bgWrap.Children.Add(bgPanel);
        WallpaperInfoText.Margin = new Thickness(0, 6, 0, 0);
        bgWrap.Children.Add(WallpaperInfoText);
        AddRow("Themes", "themes", "Home background", "\uE91B", "\uE91B",
            "Startup & new-tab background image", "Custom wallpaper shown behind the start page",
            bgWrap, wide: true, extraWords: "wallpaper image background");

        // 4. TABS
        AddRow("Tabs", "newtabs", "New tabs", "\uE710", "\uE8A7",
            "Open popups in a small window", "Sized popups open cleanly in their own window",
            PopupsInSmallWindowCheck, extraWords: "popup window");
        var tabLayoutWrap = new WrapPanel();
        DetachParent(TabLayoutButton);
        DetachParent(SidebarSizeButton);
        DetachParent(SplitButton);
        TabLayoutButton.Margin = new Thickness(0, 0, 6, 4);
        SidebarSizeButton.Margin = new Thickness(0, 0, 6, 4);
        SplitButton.Margin = new Thickness(0, 0, 0, 4);
        tabLayoutWrap.Children.Add(TabLayoutButton);
        tabLayoutWrap.Children.Add(SidebarSizeButton);
        tabLayoutWrap.Children.Add(SplitButton);
        AddRow("Tabs", "closing", "Closing and switching", "\uE8BB", "\uE737",
            "Tab bar, sidebar & split view", "Switch between side/top tabs and wide/icon sidebar, or close the split view",
            tabLayoutWrap, wide: true, extraWords: "sidebar layout split view");

        var sleepBox = new StackPanel();
        DetachParent(IdleSleepMinutesSlider);
        DetachParent(IdleSleepMinutesLabel);
        sleepBox.Children.Add(IdleSleepMinutesSlider);
        sleepBox.Children.Add(IdleSleepMinutesLabel);
        AddRow("Tabs", "memory", "Memory", "\uE708", "\uE708",
            "Idle tab sleep delay", "Suspend inactive background tabs to save RAM",
            sleepBox, wide: true, extraWords: "sleep suspend memory ram");

        var discardBox = new StackPanel();
        DetachParent(DiscardMinutesSlider);
        DetachParent(DiscardMinutesLabel);
        discardBox.Children.Add(DiscardMinutesSlider);
        discardBox.Children.Add(DiscardMinutesLabel);
        AddRow("Tabs", "memory", "Memory", "\uE708", "\uE7B8",
            "Unload idle tabs from memory", "Dispose WebView2 after longer inactivity (0 = off)",
            discardBox, wide: true, extraWords: "discard unload memory ram");

        AddRow("Tabs", "memory", "Memory", "\uE708", "\uEC32",
            "Keep current site awake", "Prevent this site from sleeping while idle",
            KeepAwakeButton, extraWords: "keep awake sleep");

        // 5. BROWSING
        AddRow("Browsing", "search", "Searching", "\uE721", "\uE721",
            "Default search engine", "Used when typing queries in the address bar",
            DefaultSearchCombo, extraWords: "search engine ecosia google");
        AddRow("Browsing", "search", "Searching", "\uE721", "\uE774",
            "Custom search URL", "Use {0} for the query, e.g. https://search.brave.com/search?q={0}",
            CustomSearchUrlBox, advanced: true, extraWords: "custom search url");
        AddRow("Browsing", "links", "Links", "\uE71B", "\uE72E",
            "Always try HTTPS first", "Upgrades typed addresses to HTTPS automatically",
            TryHttpsFirstCheck, extraWords: "https security");
        AddRow("Browsing", "links", "Links", "\uE71B", "\uE72E",
            "HTTPS-only mode", "Warn before opening sites that use plain http://",
            HttpsOnlyCheck, extraWords: "https only secure http insecure warning");
        var pageWrap = new WrapPanel();
        DetachParent(PauseButton);
        DetachParent(DarkButton);
        DetachParent(ReaderButton);
        DetachParent(PickButton);
        PauseButton.Margin = new Thickness(0, 0, 6, 4);
        DarkButton.Margin = new Thickness(0, 0, 6, 4);
        ReaderButton.Margin = new Thickness(0, 0, 6, 4);
        PickButton.Margin = new Thickness(0, 0, 0, 4);
        pageWrap.Children.Add(PauseButton);
        pageWrap.Children.Add(DarkButton);
        pageWrap.Children.Add(ReaderButton);
        pageWrap.Children.Add(PickButton);
        AddRow("Browsing", "pages", "Pages", "\uE8A5", "\uE706",
            "Current page tools", "Pause ad blocking, toggle site dark mode, reader view, or hide elements",
            pageWrap, wide: true, extraWords: "reader dark mode hide element pause ads");
        AddRow("Browsing", "video", "Video", "\uE714", "\uE8A7",
            "Auto-float playing video (PiP)", "Floats playing video in picture-in-picture when you switch tabs",
            AutoFloatVideoCheck, extraWords: "pip video float");
        AddRow("Browsing", "css", "Your own style for a site", "\uE943", "\uE774",
            "Site host", "Domain to apply custom CSS to (e.g. wikipedia.org)",
            CssHostBox, extraWords: "css style host");
        if (cssEditorBorder != null && cssButtonsWrap != null)
        {
            var cssBox = new StackPanel();
            cssBox.Children.Add(cssEditorBorder);
            cssBox.Children.Add(cssButtonsWrap);
            AddRow("Browsing", "css", "Your own style for a site", "\uE943", "\uE943",
                "Custom CSS", "Applied automatically whenever you visit that host",
                cssBox, wide: true, extraWords: "css style editor");
        }
        CssSitesList.MaxHeight = 120;
        AddRow("Browsing", "css", "Your own style for a site", "\uE943", "\uE8FD",
            "Sites with custom CSS", "Click a site to edit or remove its stylesheet",
            CssSitesList, wide: true, extraWords: "css sites list");

        // 6. SPACES & PINS
        AddRow("Spaces & Pins", "spaces", "Spaces and profiles", "\uE81E", "\uE77B",
            "Isolate browsing profile per Space", "Separate cookies and storage per Space (uses more RAM; restart to apply)",
            IsolateSpacesCheck, more: "Shared profile keeps RAM lowest. Per-Space isolation separates logins and cookies.", extraWords: "space profile isolate");
        if (folderInputGrid != null)
        {
            AddRow("Spaces & Pins", "pins", "Pin folders & Infinite Folders", "\uE718", "\uE8B7",
                "Add folder or feed", "Name + feed address (RSS/Atom or a site address) makes an Infinite Folder that keeps filling itself. Type >infinite to read it",
                folderInputGrid, wide: true, extraWords: "pin folder rss atom feed infinite live");
        }
        FoldersList.MaxHeight = 120;
        AddRow("Spaces & Pins", "pins", "Pin folders & Infinite Folders", "\uE718", "\uE8F4",
            "Folders", "Double-click an Infinite Folder to read it. Select one and press Open, Refresh or Remove",
            FoldersList, wide: true, extraWords: "folders pins infinite live feeds");

        // 7. PASSWORDS (no built-in vault)
        var keeperBtn = MakeDialogButton("Choose…");
        keeperBtn.Click += (_, _) => OpenSetupWizard(0, keeperOnly: true);
        AddRow("Passwords", "passwords", "Password manager", "\uE8D7", "\uE8D7",
            "Password manager extension", "Lemnis does not store passwords. Choose the extension that saves and fills them",
            keeperBtn, extraWords: "password manager bitwarden proton 1password extension logins");
        AddRow("Passwords", "forms", "Filling in forms", "\uE961", "\uE8AC",
            "Autofill form details", "Lets the web engine suggest details you typed before",
            GeneralAutofillCheck, extraWords: "autofill forms");

        // 8. PRIVACY
        AddRow("Privacy", "blocking", "Blocking", "\uEA18", "\uEA18",
            "Block cross-site trackers & ads", "Blocks known ad/tracker domains and cross-site tracking",
            PreventCrossSiteTrackingCheck, extraWords: "ads tracker privacy block");
        AddRow("Privacy", "clear", "Clear", "\uE74D", "\uE74D",
            "Clear browsing history", "Removes your local visit history",
            ClearHistoryBtn, extraWords: "clear history privacy");
        var clearDataBtn = MakeDialogButton("Choose…");
        clearDataBtn.Click += (_, _) => OpenClearDataDialog();
        AddRow("Privacy", "clear", "Clear", "\uE74D", "\uE74D",
            "Clear browsing data", "History, cookies, cache and more, for a time range",
            clearDataBtn, extraWords: "clear cookies cache data privacy");
        var permsBtn = MakeDialogButton("Manage…");
        permsBtn.Click += async (_, _) => await ShowPermissionsPanelAsync();
        AddRow("Privacy", "permissions", "Site permissions", "\uE8D7", "\uE8D7",
            "Site permissions", "Camera, microphone, location and notifications you allowed or blocked",
            permsBtn, extraWords: "permissions camera microphone location notifications site");

        // 9. HISTORY
        AddRow("History", "history", "History & downloads", "\uE81C", "\uE7A7",
            "Reopen closed tab", "Restores the most recently closed tab (Ctrl+Shift+T)",
            ReopenClosedTabBtn, extraWords: "reopen closed tab");
        HistoryList.MaxHeight = 160;
        AddRow("History", "history", "History & downloads", "\uE81C", "\uE81C",
            "Recent history", "Double-click any visit to open it",
            HistoryList, wide: true, extraWords: "history recent visits");
        DownloadsList.MaxHeight = 120;
        AddRow("History", "history", "History & downloads", "\uE81C", "\uE896",
            "Downloads", "Files downloaded in this profile",
            DownloadsList, wide: true, extraWords: "downloads files");

        // 10. EXTENSIONS
        var extBtn = MakeDialogButton("Manage extensions");
        extBtn.Click += (_, _) => OpenExtensionsWindow();
        AddRow("Extensions", "extensions", "Installed", "\uEA86", "\uEA86",
            "Chrome Web Store & Edge Add-ons", "Install, enable, or remove MV3 extensions",
            extBtn, extraWords: "extensions chrome web store edge addons ublock");

        // 11. KEYBOARD & MOUSE
        AddRow("Keyboard & Mouse", "mouse", "Mouse and trackpad", "\uE962", "\uE962",
            "Swipe between Spaces", "Use horizontal swipe or Shift+wheel to switch Spaces",
            HoldSwipeForHistoryCheck, extraWords: "swipe trackpad mouse spaces");
        AddRow("Keyboard & Mouse", "mouse", "Mouse and trackpad", "\uE962", "\uE962",
            "Swipe back and forward", "Swipe left or right on a page with two fingers (or touch) to go back or forward",
            SwipeNavigationCheck, extraWords: "swipe trackpad back forward history navigate gesture");
        AddRow("Tabs", "newtabs", "New tabs", "\uE710", "\uE7E8",
            "Continue where I left off", "Off: every start opens one new tab. On: reopen last session's tabs (they load when you open them)",
            ContinueCheck, extraWords: "startup restore session reopen tabs previous launch");
        AddRow("Keyboard & Mouse", "mouse", "Typing", "\uE962", "\uE962",
            "Check spelling", "Underline misspelled words in text boxes (Windows spell checker). Restart to apply",
            SpellCheckCheck, extraWords: "spell check spelling typo underline dictionary autocorrect");
        AddMoreSettingsRows();   // MainWindow.MoreSettings.cs (settings rows built in C# from 0.14.44 on)
        var shortcutsGrid = new TextBlock
        {
            FontSize = 12,
            LineHeight = 22,
            Text = "Ctrl+L  Focus address bar          Ctrl+K / Ctrl+Shift+A  Tab search\n"
                 + "Ctrl+T  New tab                    Ctrl+W  Close tab\n"
                 + "Ctrl+Shift+T  Reopen closed tab    Ctrl+S  Toggle sidebar\n"
                 + "Ctrl+D  Pin / unpin tab            Ctrl+F  Find in page\n"
                 + "Ctrl+Y  History                    Ctrl+Shift+E  Extensions\n"
                 + "Ctrl+Shift+C  Copy address         Ctrl+Shift+R  Reading mode\n"
                 + "Ctrl+Shift+H  Hide element         Alt+Click  Peek at a link\n"
                 + "Ctrl+N  New window (drag a tab out of the window too)"
        };
        AddRow("Keyboard & Mouse", "shortcuts", "Shortcuts", "\uE765", "\uE765",
            "Keyboard shortcuts", "Built-in shortcuts for navigation, tabs, and tools",
            shortcutsGrid, wide: true, extraWords: "shortcuts keyboard hotkeys");

        // 12. CARD (membership card, MainWindow.Card.cs)
        AddCardSettingsRows();

        // 13. ABOUT
        var ver = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "0.12.0";
        var diagBtn = MakeDialogButton("Check DRM, passkeys and memory");
        diagBtn.Click += async (_, _) => await RunDiagnosticsAsync();
        AddRow("About", "about", "About Lemnis", "\uE946", "\uE946",
            $"Lemnis {ver}", "Windows WPF + WebView2",
            diagBtn, extraWords: "about version diagnostics drm passkeys ram");
        AddDefaultBrowserSettingsRow();
        var autoUpdCheck = new CheckBox { IsChecked = _settings.AutoUpdate };
        autoUpdCheck.Checked += (_, _) => { _settings.AutoUpdate = true; QueueSave(); };
        autoUpdCheck.Unchecked += (_, _) => { _settings.AutoUpdate = false; QueueSave(); };
        AddRow("About", "updates", "Updates", "\uE777", "\uE895",
            "Check for updates automatically", "Looks for a newer version each time Lemnis opens and installs it when you close the app. Never restarts on its own",
            autoUpdCheck, extraWords: "update updates version signed");
        var feedBox = new TextBox { Text = _settings.UpdateFeedUrl };
        feedBox.LostFocus += (_, _) => { _settings.UpdateFeedUrl = feedBox.Text.Trim(); QueueSave(); };
        AddRow("About", "updates", "Updates", "\uE777", "\uE774",
            "Update feed address", "https:// address of the update feed (empty = updates off)",
            feedBox, advanced: true, extraWords: "update feed url");
        var updNowBtn = MakeDialogButton("Check for updates now");
        updNowBtn.Click += async (_, _) => await CheckForUpdateAsync(quiet: false);
        AddRow("About", "updates", "Updates", "\uE777", "\uE72C",
            "Check now", "Looks for a newer version right away",
            updNowBtn, extraWords: "update check now");
        AddRow("About", "developer", "Developer", "\uEC7A", "\uE777",
            "Reset all settings to defaults", "Restores default preferences",
            SettingsResetDefaultsButton, advanced: true, extraWords: "reset defaults");
    }

    private static FrameworkElement? DetachAndReturn(FrameworkElement? element)
    {
        if (element != null) DetachParent(element);
        return element;
    }

    private static DependencyObject? DetachParent(UIElement element)
    {
        var parent = LogicalTreeHelper.GetParent(element) ?? VisualTreeHelper.GetParent(element);
        if (parent is Panel p) p.Children.Remove(element);
        else if (parent is Decorator d) d.Child = null;
        else if (parent is ContentControl c) c.Content = null;
        return parent;
    }

    private static TextBlock MakeGlyph(string glyph, double size) => new()
    {
        Text = glyph,
        FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontSize = size
    };

}

internal static class TextBlockSearchExtensions
{
    public static TextBlock WithSubtle(this TextBlock tb)
    {
        tb.SetResourceReference(TextBlock.ForegroundProperty, "SubtleBrush");
        return tb;
    }
}

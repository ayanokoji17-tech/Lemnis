using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Lemnis;

public partial class MainWindow
{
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
}

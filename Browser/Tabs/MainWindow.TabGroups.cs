using System.Windows;
using System.Windows.Controls;

namespace Lemnis;

/// <summary>Keeps the derived group state (label on the first tab, hidden flag) of one Space up to date.</summary>
public static class TabGroups
{
    public static readonly string[] Palette = { "#E5534B", "#E8A33D", "#D9C84A", "#4FB36B", "#3FA7C9", "#5B7CFA", "#A66BE0", "#E069A8" };

    public static void Refresh(SpaceInfo sp)
    {
        var tabs = sp.Tabs.ToList();
        var seen = new HashSet<string>();
        foreach (var t in tabs)
        {
            if (!t.HasGroup) { t.GroupHidden = false; t.GroupLabel = ""; continue; }
            bool first = seen.Add(t.GroupName);
            t.GroupHidden = t.GroupCollapsed && !first;
            if (!first) { t.GroupLabel = ""; continue; }
            int count = tabs.Count(x => x.GroupName == t.GroupName);
            t.GroupLabel = t.GroupCollapsed ? $"{t.GroupName} ▸{count}" : t.GroupName;
        }
    }
}

// Tab groups (0.14.33): right-click a tab > "Add to group". A group is a name + colour inside one Space (colour bar on its tabs,
// the name on its first tab). "Collapse group" hides all but the first tab; opening a hidden tab expands the group again.
public partial class MainWindow
{
    private void AddTabGroupItems(ContextMenu menu, BrowserTab tab)
    {
        var sp = _spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (sp is null) return;
        menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "Add to group" };
        var neu = new MenuItem { Header = "New group…" };
        neu.Click += (_, _) =>
        {
            string name = AskGroupName();
            if (name.Length == 0) return;
            var existing = sp.Tabs.FirstOrDefault(t => t.GroupName == name);
            string color = existing?.GroupColor ?? NextGroupColor(sp);
            SetTabGroup(tab, sp, name, color);
        };
        add.Items.Add(neu);
        foreach (var g in sp.Tabs.Where(t => t.HasGroup).GroupBy(t => t.GroupName).Select(x => x.First()).ToList())
        {
            var mi = new MenuItem { Header = g.GroupName.Replace("_", "__"), IsChecked = tab.GroupName == g.GroupName };
            string gn = g.GroupName, gc = g.GroupColor;
            mi.Click += (_, _) => SetTabGroup(tab, sp, gn, gc);
            add.Items.Add(mi);
        }
        menu.Items.Add(add);
        if (tab.HasGroup)
        {
            var coll = new MenuItem { Header = tab.GroupCollapsed ? "Expand group" : "Collapse group" };
            coll.Click += (_, _) => SetGroupCollapsed(tab, !tab.GroupCollapsed);
            menu.Items.Add(coll);
            var rm = new MenuItem { Header = "Remove from group" };
            rm.Click += (_, _) => SetTabGroup(tab, sp, "", "");
            menu.Items.Add(rm);
        }
    }

    private static string NextGroupColor(SpaceInfo sp)
    {
        int n = sp.Tabs.Where(t => t.HasGroup).Select(t => t.GroupName).Distinct().Count();
        return TabGroups.Palette[n % TabGroups.Palette.Length];
    }

    private void SetTabGroup(BrowserTab tab, SpaceInfo sp, string name, string color)
    {
        bool collapsed = sp.Tabs.FirstOrDefault(t => name.Length > 0 && t != tab && t.GroupName == name)?.GroupCollapsed ?? false;
        tab.GroupName = name;
        tab.GroupColor = color;
        tab.GroupCollapsed = collapsed && tab == _active ? false : collapsed;
        TabGroups.Refresh(sp);
        QueueSave();
    }

    private void SetGroupCollapsed(BrowserTab tab, bool collapsed)
    {
        var sp = _spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (sp is null || !tab.HasGroup) return;
        foreach (var t in sp.Tabs.Where(t => t.GroupName == tab.GroupName)) t.GroupCollapsed = collapsed;
        TabGroups.Refresh(sp);
        QueueSave();
    }

    private string AskGroupName()
    {
        var box = new TextBox { Margin = new Thickness(0, 0, 0, 10) };
        var ok = MakeDialogButton("Create");
        ok.IsDefault = true;
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(box);
        panel.Children.Add(ok);
        var win = new Window { Title = "New tab group", Owner = this, Content = panel, Background = DialogColors().Bg, Width = 300,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        ok.Click += (_, _) => win.DialogResult = true;
        win.Loaded += (_, _) => box.Focus();
        return win.ShowDialog() == true ? box.Text.Trim() : "";
    }
}

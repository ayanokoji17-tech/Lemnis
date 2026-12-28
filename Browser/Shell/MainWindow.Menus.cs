using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace Lemnis;

// Click handlers and context menus for items that live inside DataTemplates / Styles.
// They are attached here (in code) instead of in XAML because event hookups inside
// templates caused "Set connectionId threw an exception" at startup.
public partial class MainWindow
{
    private void InitTemplateEvents()
    {
        AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnTemplateButtonClick));
        AddHandler(FrameworkElement.ContextMenuOpeningEvent, new ContextMenuEventHandler(OnTemplateContextMenuOpening));
    }

    private void OnTemplateButtonClick(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is not Button b || b.Tag is not string tag) return;
        if (tag == "pin") Pin_Click(b, e);
        else if (tag == "tabclose") TabClose_Click(b, e);
    }

    private void OnTemplateContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        DependencyObject? d = e.OriginalSource as DependencyObject;
        while (d != null)
        {
            if (d is Button b)
            {
                if (b.Tag is string tag && tag == "pin" && b.DataContext is PinnedSite pin)
                {
                    ShowMenu(b, BuildPinMenu(pin));
                    e.Handled = true;
                    return;
                }
                if (b.Name == "PickButton")
                {
                    var menu = new ContextMenu();
                    menu.Items.Add(MakeItem("Restore hidden elements on this site", null, RestoreHidden_Click));
                    ShowMenu(b, menu);
                    e.Handled = true;
                    return;
                }
            }
            else if (d is ListBoxItem item)
            {
                if (item.DataContext is BrowserTab tab)
                {
                    var menu = new ContextMenu();
                    menu.Items.Add(MakeItem("Pin tab (Ctrl+D)", tab, TabContextPin_Click));
                    menu.Items.Add(MakeItem("Duplicate tab", tab, TabContextDuplicate_Click));
                    menu.Items.Add(MakeItem(tab.IsMuted ? "Unmute tab" : "Mute tab", tab, TabContextMute_Click));
                    AddTabVolumeItems(menu, tab);   // MainWindow.TabVolume.cs
                    menu.Items.Add(MakeItem(IsKeepAwake(tab) ? "Let this site sleep" : "Keep this site awake", tab, TabContextKeepAwake_Click));
                    AddTabGroupItems(menu, tab);   // MainWindow.TabGroups.cs
                    menu.Items.Add(new Separator());
                    AddTabCloseItems(menu, tab);   // MainWindow.TabMenu.cs
                    menu.Items.Add(MakeItem("Close tab (Ctrl+W)", tab, TabContextClose_Click));
                    ShowMenu(item, menu);
                    e.Handled = true;
                    return;
                }
                if (item.DataContext is SpaceInfo sp)
                {
                    var menu = new ContextMenu();
                    menu.Items.Add(MakeItem("Rename space...", sp, SpaceContextRename_Click));
                    menu.Items.Add(MakeItem("Space colour...", sp, SpaceContextColor_Click));
                    menu.Items.Add(new Separator());
                    menu.Items.Add(MakeItem("Delete space", sp, SpaceContextDelete_Click));
                    ShowMenu(item, menu);
                    e.Handled = true;
                    return;
                }
            }

            d = (d is Visual || d is Visual3D)
                ? VisualTreeHelper.GetParent(d)
                : LogicalTreeHelper.GetParent(d);
        }
    }

    private ContextMenu BuildPinMenu(PinnedSite pin)
    {
        var menu = new ContextMenu();
        menu.Items.Add(MakeItem("Unpin to regular tabs", pin, PinUnpinToTab_Click));
        menu.Items.Add(MakeItem("Unload tab (free memory)", pin, PinUnload_Click));
        menu.Items.Add(new Separator());
        menu.Items.Add(MakeItem("Remove pin", pin, PinRemove_Click));
        return menu;
    }

    private static MenuItem MakeItem(string header, object? context, RoutedEventHandler handler)
    {
        var mi = new MenuItem { Header = header };
        if (context != null) mi.DataContext = context;
        mi.Click += handler;
        return mi;
    }

    private static void ShowMenu(FrameworkElement target, ContextMenu menu)
    {
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }
}

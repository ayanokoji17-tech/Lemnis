using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Lemnis;

// Drag a tab onto the Pins grid to pin it (0.14.76, queue 4 item 51). Same drag as reorder / split (MainWindow.SplitDrag.cs):
// while a tab is being dragged the (possibly empty) Pins area grows to a small drop target; letting go on it runs the
// same action as the tab menu "Pin tab" (PinTabAsync). Tabs already pinned are not in the tab list, so they cannot be dropped.
public partial class MainWindow
{
    private void WirePinDrop()
    {
        WirePinDrop(PinList);
        WirePinDrop(HorizontalPinList);
    }

    private void WirePinDrop(ItemsControl pinList)
    {
        pinList.AllowDrop = true;
        pinList.Background = Brushes.Transparent;   // an ItemsControl only receives drops over painted pixels
        pinList.DragEnter += PinList_DragOver;
        pinList.DragOver += PinList_DragOver;
        pinList.Drop += (s, e) =>
        {
            if (!e.Data.GetDataPresent(TabDragFormat) || e.Data.GetData(TabDragFormat) is not BrowserTab tab) return;
            e.Handled = true;
            _tabDropAccepted = true;
            PinDropHint(false);
            _ = PinTabAsync(tab);
        };
    }

    private void PinList_DragOver(object sender, DragEventArgs e)
    {
        bool ok = e.Data.GetDataPresent(TabDragFormat) && e.Data.GetData(TabDragFormat) is BrowserTab t && !string.IsNullOrWhiteSpace(t.Url);
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>While a tab is dragged, make sure the Pins area is tall enough to drop on.</summary>
    private void PinDropHint(bool dragging) => PinList.MinHeight = dragging ? 40 : 0;
}

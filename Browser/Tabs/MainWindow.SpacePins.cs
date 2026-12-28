using System.Text.Json;

namespace Lemnis;

// Pinned sites are kept per Space. `_pins` (what the three pin lists on screen are bound to) always shows the ACTIVE Space's pins;
// SpaceInfo.Pins is the saved copy of every Space.
//  - SwitchSpaceAsync: SyncPinsToCurrentSpace() before leaving, ShowPinsOfSpace() after the new Space is current.
//  - Saving (SaveState in MainWindow.xaml.cs) calls SyncPinsToCurrentSpace() first.
//  - AllPinnedSites() is for code that must see every Space's pinned live tabs (hiding web views, sleeping tabs, extensions).
//  - First start after updating: every Space gets its own copy of the old shared pin list (SplitPinsPerSpace), then they change on their own.
//    A Space created later starts with no pins.
public partial class MainWindow
{
    private void SyncPinsToCurrentSpace()
    {
        if (_current != null) _current.Pins = _pins.ToList();
    }

    private IEnumerable<PinnedSite> AllPinnedSites()
    {
        SyncPinsToCurrentSpace();
        return _spaces.SelectMany(s => s.Pins ?? new List<PinnedSite>()).Concat(_pins).Distinct().ToList();
    }

    private void SplitPinsPerSpace()
    {
        foreach (var sp in _spaces)
        {
            if (sp.Pins != null) continue;
            sp.Pins = new List<PinnedSite>();
            foreach (var p in _settings.Pins)
            {
                try
                {
                    var copy = JsonSerializer.Deserialize<PinnedSite>(JsonSerializer.Serialize(p));   // the same saved fields, a separate object per Space
                    if (copy != null) sp.Pins.Add(copy);
                }
                catch { }
            }
        }
    }

    private void ShowPinsOfSpace(SpaceInfo space)
    {
        space.Pins ??= new List<PinnedSite>();
        _pins.Clear();
        foreach (var p in space.Pins)
        {
            _pins.Add(p);
            p.LoadIcon();
        }
    }
}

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
    // ---------------------------------------------------------------- persistence

    private void QueueSave()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        if (SuppressExitSaveOnce) return;   // restore-from-backup already wrote the restored settings.json
        if (!_isPrimaryOwner)
        {
            // Keep this window's current space pins synced back to settings even from extra windows
            try
            {
                SyncPinsToCurrentSpace();
                if (_current != null)
                {
                    var match = _settings.Spaces.FirstOrDefault(s => s.Name == _current.Name);
                    if (match != null) match.Pins = _pins.ToList();
                }
                _settings.Pins = _pins.ToList();
                _settings.Save();
            }
            catch { }
            return;
        }
        try
        {
            foreach (var sp in _spaces)
            {
                if (!_settings.ContinueWhereLeftOff) sp.SavedTabs = new();   // fresh start: open tabs are not kept on disk
                else if (sp.Tabs.Count > 0)   // a Space not opened yet this session keeps its saved tabs
                    sp.SavedTabs = sp.Tabs.Where(t => !t.IsPrivate && !string.IsNullOrWhiteSpace(t.Url))
                        .Select(t => new TabState { Url = t.Url, Title = t.Title, GroupName = t.GroupName, GroupColor = t.GroupColor, GroupCollapsed = t.GroupCollapsed }).ToList();
            }
            SyncPinsToCurrentSpace();
            _settings.Spaces = _spaces.ToList();
            _settings.Pins = _pins.ToList();
            _settings.Save();
        }
        catch
        {
            // saving is best-effort
        }
    }
}

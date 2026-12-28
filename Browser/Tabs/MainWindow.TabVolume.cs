using System.Globalization;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Per-tab volume (0.14.106, queue 7 item 83). Right-click a tab > "Volume": 100 / 75 / 50 / 25 %. The engine has no per-tab volume
// API, so a script sets `volume` on every <video>/<audio> element of the page, re-applies it when new media appears (MutationObserver)
// and when playback starts, and BuildTabs re-runs it after every navigation (NavigationCompleted in MainWindow.xaml.cs). Limits: the
// page's own volume slider can override it (it is applied again on the next play), and audio made with Web Audio (games, some
// web apps) is not affected: use Mute for those. 100 % removes the limit. Not remembered after the tab is closed. UNVERIFIED.
public partial class MainWindow
{
    private void AddTabVolumeItems(ContextMenu menu, BrowserTab tab)
    {
        var sub = new MenuItem { Header = tab.Volume >= 0.999 ? "Volume" : $"Volume ({Math.Round(tab.Volume * 100)}%)" };
        foreach (int pct in new[] { 100, 75, 50, 25 })
        {
            int p = pct;
            var mi = new MenuItem { Header = p + " %", IsCheckable = true, IsChecked = Math.Abs(tab.Volume * 100 - p) < 1 };
            mi.Click += (_, _) => { tab.Volume = p / 100.0; _ = ApplyTabVolumeAsync(tab); };
            sub.Items.Add(mi);
        }
        menu.Items.Add(sub);
    }

    private async Task ApplyTabVolumeAsync(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;
        if (core is null) return;
        string v = tab.Volume.ToString("0.##", CultureInfo.InvariantCulture);
        string js = "(function(v){window.__qbVol=v;function ap(){var m=document.querySelectorAll('video,audio');for(var i=0;i<m.length;i++){try{m[i].volume=window.__qbVol;}catch(e){}}}ap();" +
            "if(!window.__qbVolObs){window.__qbVolObs=new MutationObserver(ap);window.__qbVolObs.observe(document.documentElement,{childList:true,subtree:true});" +
            "document.addEventListener('play',function(e){try{if(e.target&&e.target.volume!==undefined)e.target.volume=window.__qbVol;}catch(x){}},true);}})(" + v + ");";
        try { await core.ExecuteScriptAsync(js); } catch { }
    }
}

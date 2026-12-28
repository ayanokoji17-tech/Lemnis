using System.Windows.Media;
using System.Collections.ObjectModel;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Lemnis;

public partial class MainWindow
{
    // ---------------------------------------------------------------- injected scripts

    private const string BootstrapScript = """
(function () {
  if (window.__qbBoot) return;
  window.__qbBoot = true;
  function post(o) { try { window.chrome.webview.postMessage(JSON.stringify(o)); } catch (e) {} }

  // Alt+Click link peek
  document.addEventListener('click', function (e) {
    if (!e.altKey) return;
    var a = e.target && e.target.closest ? e.target.closest('a[href]') : null;
    if (!a) return;
    e.preventDefault();
    e.stopPropagation();
    post({ type: 'peek', url: a.href });
  }, true);

  // Forward browser shortcuts and Alt/Ctrl horizontal space swipes from inside the page
  document.addEventListener('keydown', function (e) {
    if (e.key === 'Escape' && !e.repeat) post({ type: 'esc' });   // kiosk mode: Esc twice leaves (never prevented, pages still get it)
    if (e.key === 'F11' && !e.ctrlKey && !e.altKey && !e.metaKey && !e.shiftKey) {
      e.preventDefault();
      e.stopPropagation();
      post({ type: 'key', key: 'fullscreen', shift: false });
      return;
    }
    if (e.key === 'F5' && !e.ctrlKey && !e.altKey && !e.metaKey) {
      e.preventDefault();
      e.stopPropagation();
      post({ type: 'key', key: 'r', shift: false });
      return;
    }
    if (e.ctrlKey && e.altKey && !e.metaKey && (e.key === 'ArrowLeft' || e.key === 'ArrowRight')) {
      e.preventDefault();
      e.stopPropagation();
      post({ type: 'space', dir: e.key === 'ArrowRight' ? 1 : -1 });
      return;
    }
    if (e.key === 'F5' && (e.ctrlKey || e.shiftKey) && !e.altKey && !e.metaKey) {
      e.preventDefault();
      e.stopPropagation();
      post({ type: 'key', key: 'hardreload', shift: false });
      return;
    }
    if (e.ctrlKey && e.shiftKey && !e.altKey && e.key === 'Delete') {
      e.preventDefault();
      e.stopPropagation();
      post({ type: 'key', key: 'cleardata', shift: true });
      return;
    }
    if (!e.ctrlKey || e.altKey || e.metaKey) return;
    var k = (e.key || '').toLowerCase();
    var tg = e.target || {};
    var tn = (tg.tagName || '').toLowerCase();
    var anyField = tn === 'input' || tn === 'textarea' || tn === 'select' || !!tg.isContentEditable;
    var richField = tn === 'textarea' || !!tg.isContentEditable;
    if (e.code === 'BracketLeft') k = '['; else if (e.code === 'BracketRight') k = ']';
    var __qbk = (e.shiftKey ? 'S+' : '') + k;
    var ok = e.shiftKey
      ? (k === 'a' || k === 'd' || k === 'r' || k === 't' || k === 's' || k === 'p' || k === 'n' || k === 'h' || k === 'e' || k === 'c' || k === '[' || k === ']' || k === 'b' || k === 'o' || k === 'j' || k === 'k' || k === 'u' || k === 'x' || (k === 'y' && !anyField) || (k === 'v' && !anyField))
      : (k === ',' || k === '=' || k === '+' || k === '-' || k === '0' || k === 'f' || (k === 'k' && !richField) || (k === 'y' && !anyField) || (k === 'u' && !richField) || (k.length === 1 && 'ltwsdrhn123456789'.indexOf(k) >= 0));
    if (!ok && window.__qbKeys && window.__qbKeys[__qbk] === true) ok = true;   // custom shortcut (MainWindow.Shortcuts.cs)
    if (!ok) return;
    e.preventDefault();
    e.stopPropagation();
    post({ type: 'key', key: k, shift: !!e.shiftKey });
  }, true);

  var __qbWheelAccum = 0, __qbWheelAt = 0, __qbLastSwipe = 0, __qbWheelSwiped = false;
  document.addEventListener('wheel', function (e) {
    if (!e.altKey && !e.ctrlKey) return;
    var dx = Math.abs(e.deltaX) >= Math.abs(e.deltaY) ? e.deltaX : (e.shiftKey ? e.deltaY : 0);
    if (Math.abs(dx) < 4) return;
    var now = Date.now();
    if (now - __qbWheelAt > 220) { __qbWheelAccum = 0; __qbWheelSwiped = false; }
    __qbWheelAt = now;
    if (__qbWheelSwiped) { e.preventDefault(); return; }
    __qbWheelAccum += dx;
    if (Math.abs(__qbWheelAccum) >= 60 && now - __qbLastSwipe > 450) {
      e.preventDefault();
      var dir = __qbWheelAccum > 0 ? 1 : -1;
      __qbWheelSwiped = true;
      __qbWheelAccum = 0;
      __qbLastSwipe = now;
      post({ type: 'space', dir: dir });
    }
  }, { passive: false, capture: true });

  // Swipe back / forward: two-finger touchpad swipe (horizontal wheel) and touch swipe.
  // Skipped when the page itself can scroll sideways under the pointer, or inside text fields.
  function __qbCanScrollX(el, dx) {
    for (var n = el; n && n !== document.documentElement && n.nodeType === 1; n = n.parentElement) {
      var cs = getComputedStyle(n);
      var ox = cs.overflowX;
      if ((ox === 'auto' || ox === 'scroll') && n.scrollWidth > n.clientWidth + 1) {
        if (dx < 0 && n.scrollLeft > 0) return true;
        if (dx > 0 && n.scrollLeft + n.clientWidth < n.scrollWidth - 1) return true;
      }
    }
    var de = document.scrollingElement || document.documentElement;
    if (de && de.scrollWidth > de.clientWidth + 1) {
      if (dx < 0 && de.scrollLeft > 0) return true;
      if (dx > 0 && de.scrollLeft + de.clientWidth < de.scrollWidth - 1) return true;
    }
    return false;
  }
  function __qbIsField(t) {
    var tn = ((t && t.tagName) || '').toLowerCase();
    return tn === 'input' || tn === 'textarea' || tn === 'select' || !!(t && t.isContentEditable);
  }
  var __qbOwnSwipeHosts = ['youtube.com','youtu.be','instagram.com','twitter.com','x.com','reddit.com','tiktok.com','open.spotify.com','photos.google.com','maps.google.com','figma.com','canva.com','notion.so','discord.com'];
  function __qbSiteHasOwnSwipe() {
    try {
      var h = (location.hostname || '').toLowerCase();
      for (var i = 0; i < __qbOwnSwipeHosts.length; i++) {
        var s = __qbOwnSwipeHosts[i];
        if (h === s || h.endsWith('.' + s)) return true;
      }
    } catch (err) {}
    return false;
  }
  var __qbNavAt = 0, __qbNavBlocked = false, __qbNavAxisSet = false;
  document.addEventListener('wheel', function (e) {
    if (window.__qbSwipeNav === false) return;
    if (e.altKey || e.ctrlKey || e.shiftKey || e.metaKey) return;
    var ax = Math.abs(e.deltaX), ay = Math.abs(e.deltaY);
    var now = Date.now();
    if (now - __qbNavAt > 220) { __qbNavBlocked = false; __qbNavAxisSet = false; }
    __qbNavAt = now;
    if (!__qbNavAxisSet) {
      if (ax < 2 && ay < 2) return;
      __qbNavAxisSet = true;
      if (ax < ay * 1.15) { __qbNavBlocked = true; return; }
    }
    if (__qbNavBlocked || ax < 1.5 || ax < ay * 1.1) return;
    // a swipe that began by scrolling the page sideways, or on a site with its own swipe navigation, never turns into back / forward
    if (__qbIsField(e.target) || __qbCanScrollX(e.target, e.deltaX) || __qbSiteHasOwnSwipe()) { __qbNavBlocked = true; return; }
    post({ type: 'swipe', dx: e.deltaX });
  }, { passive: true, capture: true });

  var __qbTx = 0, __qbTy = 0, __qbTt = 0, __qbTarget = null;
  document.addEventListener('touchstart', function (e) {
    if (e.touches.length !== 1) { __qbTarget = null; return; }
    __qbTx = e.touches[0].clientX; __qbTy = e.touches[0].clientY; __qbTt = Date.now(); __qbTarget = e.target;
  }, { passive: true, capture: true });
  document.addEventListener('touchend', function (e) {
    if (window.__qbSwipeNav === false || !__qbTarget || !e.changedTouches.length) return;
    var dx = e.changedTouches[0].clientX - __qbTx, dy = e.changedTouches[0].clientY - __qbTy;
    var t = __qbTarget; __qbTarget = null;
    if (Date.now() - __qbTt > 600 || Math.abs(dx) < 110 || Math.abs(dx) < Math.abs(dy) * 2) return;
    if (__qbIsField(t) || __qbCanScrollX(t, -dx) || __qbSiteHasOwnSwipe()) return;
    post({ type: 'nav', dir: dx < 0 ? 1 : -1 });   // finger moves right = back
  }, { passive: true, capture: true });

})();
""";

    private const string ReaderScript = """
(function () {
  var id = 'qb-reader';
  var ex = document.getElementById(id);
  if (ex) { ex.remove(); return 'off'; }
  var src = document.querySelector('article') || document.querySelector('main') || document.body;
  var o = document.createElement('div');
  o.id = id;
  o.style.cssText = 'position:fixed;top:0;left:0;right:0;bottom:0;z-index:2147483647;background:#faf7f0;color:#1b1b1b;overflow:auto;';
  var w = document.createElement('div');
  w.style.cssText = 'max-width:680px;margin:0 auto;padding:56px 28px;font:19px/1.72 Georgia,serif;';
  var h = document.createElement('h1');
  h.textContent = document.title;
  h.style.cssText = 'font-size:34px;line-height:1.15;margin:0 0 28px;font-weight:normal;';
  w.appendChild(h);
  var parts = src.querySelectorAll('p,h2,h3,h4,li,blockquote,pre,img');
  parts.forEach(function (n) {
    var tag = n.tagName.toLowerCase();
    if (tag === 'img') {
      var i = document.createElement('img');
      i.src = n.src;
      i.style.cssText = 'max-width:100%;height:auto;display:block;margin:20px 0;border-radius:8px;';
      w.appendChild(i);
      return;
    }
    var t = (n.textContent || '').trim();
    if (t.length < 2) return;
    var c = document.createElement(tag === 'li' ? 'p' : tag);
    c.textContent = t;
    c.style.margin = '0 0 18px';
    w.appendChild(c);
  });
  o.appendChild(w);
  document.body.appendChild(o);
  return 'on';
})();
""";

    private const string PickerScript = """
(function () {
  if (window.__qbPick) return;
  window.__qbPick = true;
  var last = null;
  function sel(el) {
    var parts = [];
    while (el && el.nodeType === 1 && el !== document.body && el !== document.documentElement) {
      if (el.id) { parts.unshift('#' + CSS.escape(el.id)); break; }
      var s = el.tagName.toLowerCase();
      var p = el.parentNode;
      if (p) {
        var sib = Array.prototype.filter.call(p.children, function (c) { return c.tagName === el.tagName; });
        if (sib.length > 1) s += ':nth-of-type(' + (sib.indexOf(el) + 1) + ')';
      }
      parts.unshift(s);
      el = el.parentElement;
    }
    return parts.join(' > ');
  }
  function over(e) {
    if (last) last.style.outline = '';
    last = e.target;
    last.style.outline = '2px solid #2F6BFF';
  }
  function stop() {
    document.removeEventListener('mouseover', over, true);
    document.removeEventListener('click', click, true);
    document.removeEventListener('keydown', key, true);
    if (last) last.style.outline = '';
    window.__qbPick = false;
  }
  function click(e) {
    e.preventDefault();
    e.stopPropagation();
    var s = sel(e.target);
    stop();
    window.chrome.webview.postMessage(JSON.stringify({ type: 'hide', selector: s }));
  }
  function key(e) { if (e.key === 'Escape') stop(); }
  document.addEventListener('mouseover', over, true);
  document.addEventListener('click', click, true);
  document.addEventListener('keydown', key, true);
})();
""";

    private const string DarkCss = """
html,body{color-scheme:dark!important}
::selection{background:#3b82f6!important;color:#fff!important}
input:not([type=checkbox]):not([type=radio]):not([type=range]):not([type=color]),textarea,select{
  background-color:#232329!important;color:#e4e4e7!important;border-color:#3a3a44!important
}
""";

    private const string SmartDarkScript = """
(function(enable){
  var KEY='__qbSmartDark';
  function stop(){
    if(window[KEY]){
      try{window[KEY].obs.disconnect();}catch(e){}
      delete window[KEY];
    }
    var tagged=document.querySelectorAll('[data-qb-dm]');
    for(var i=0;i<tagged.length;i++){
      var el=tagged[i];
      if(el.dataset.qbOrigBg!==undefined){el.style.backgroundColor=el.dataset.qbOrigBg;delete el.dataset.qbOrigBg;}
      if(el.dataset.qbOrigFg!==undefined){el.style.color=el.dataset.qbOrigFg;delete el.dataset.qbOrigFg;}
      if(el.dataset.qbOrigBd!==undefined){el.style.borderColor=el.dataset.qbOrigBd;delete el.dataset.qbOrigBd;}
      if(el.dataset.qbOrigBs!==undefined){el.style.boxShadow=el.dataset.qbOrigBs;delete el.dataset.qbOrigBs;}
      delete el.dataset.qbDm;
    }
    document.documentElement.removeAttribute('data-qb-dark');
  }
  if(!enable){stop();return;}
  if(window[KEY])return;
  document.documentElement.setAttribute('data-qb-dark','1');

  function parseRgba(c){
    if(!c||c==='transparent')return null;
    var m=c.match(/rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([0-9.]+))?\)/);
    if(!m)return null;
    var a=m[4]===undefined?1:parseFloat(m[4]);
    return [parseInt(m[1],10),parseInt(m[2],10),parseInt(m[3],10),a];
  }
  function lum(rgb){
    return (0.2126*rgb[0]+0.7152*rgb[1]+0.0722*rgb[2])/255;
  }
  function sat(rgb){
    var mx=Math.max(rgb[0],rgb[1],rgb[2]),mn=Math.min(rgb[0],rgb[1],rgb[2]);
    return mx===0?0:(mx-mn)/mx;
  }
  function isMediaOrBrand(el){
    var t=el.tagName;
    if(!t)return true;
    t=t.toUpperCase();
    if(t==='IMG'||t==='VIDEO'||t==='PICTURE'||t==='CANVAS'||t==='SVG'||t==='PATH'||t==='IFRAME'||t==='AUDIO'||t==='SOURCE')return true;
    var cls=(typeof el.className==='string'?el.className:'').toLowerCase();
    var id=(el.id||'').toLowerCase();
    if(/\b(logo|brand|avatar|badge|emoji|icon-bg)\b/.test(cls)||/\b(logo|brand)\b/.test(id))return true;
    return false;
  }
  function isChromeBar(el){
    var t=(el.tagName||'').toUpperCase();
    return t==='HEADER'||t==='FOOTER'||t==='NAV';
  }
  function darkBg(rgb,depth){
    var l=lum(rgb),s=sat(rgb);
    if(l<0.38)return null; // already dark!
    if(s>0.38)return null; // saturated accent button/banner: keep brand color
    var base=l>0.88?24:(l>0.72?32:40);
    var lift=Math.min(12,depth*2);
    var v=base+lift;
    var a=rgb[3];
    if(a<0.99)return 'rgba('+v+','+v+','+(v+5)+','+a+')';
    return 'rgb('+v+','+v+','+(v+5)+')';
  }
  function lightFg(rgb){
    var l=lum(rgb),s=sat(rgb);
    if(l>0.62)return null; // already light!
    if(s>0.35){
      // Boost bright accent/link text slightly so it reads cleanly on dark surfaces
      var r=Math.min(255,Math.round(rgb[0]+(255-rgb[0])*0.42));
      var g=Math.min(255,Math.round(rgb[1]+(255-rgb[1])*0.42));
      var b=Math.min(255,Math.round(rgb[2]+(255-rgb[2])*0.42));
      return 'rgb('+r+','+g+','+b+')';
    }
    var v=l<0.22?230:(l<0.38?198:168);
    return 'rgb('+v+','+v+','+(v+4)+')';
  }
  function process(el,depth){
    if(!el||el.nodeType!==1||isMediaOrBrand(el))return;
    var cs;
    try{cs=getComputedStyle(el);}catch(e){return;}
    var changed=false;
    var bgImg=cs.backgroundImage;
    var hasBgImg=bgImg&&bgImg!=='none'&&!bgImg.startsWith('linear-gradient(rgba');
    var bg=parseRgba(cs.backgroundColor);
    var chrome=isChromeBar(el);
    var skipChromeBg=chrome&&bg&&lum(bg)<0.5;
    if(bg&&bg[3]>0.05&&!hasBgImg&&!skipChromeBg){
      var nbg=darkBg(bg,depth);
      if(nbg){
        if(el.dataset.qbOrigBg===undefined)el.dataset.qbOrigBg=el.style.backgroundColor||'';
        el.style.setProperty('background-color',nbg,'important');
        changed=true;
      }
    }
    var fg=parseRgba(cs.color);
    if(fg&&fg[3]>0.1){
      var nfg=lightFg(fg);
      if(nfg){
        if(el.dataset.qbOrigFg===undefined)el.dataset.qbOrigFg=el.style.color||'';
        el.style.setProperty('color',nfg,'important');
        changed=true;
      }
    }
    var bd=parseRgba(cs.borderTopColor);
    if(bd&&bd[3]>0.05&&lum(bd)>0.68&&sat(bd)<0.3){
      if(el.dataset.qbOrigBd===undefined)el.dataset.qbOrigBd=el.style.borderColor||'';
      el.style.setProperty('border-color','rgb(56,56,64)','important');
      changed=true;
    }
    if(changed)el.dataset.qbDm='1';
  }
  function scan(root){
    if(!root||root.nodeType!==1)return;
    process(root,0);
    var list=root.querySelectorAll('body,main,article,section,aside,header,footer,nav,div,p,h1,h2,h3,h4,h5,h6,span,a,li,ul,ol,td,th,tr,table,form,label,button,pre,code,blockquote,strong,em,small');
    var max=Math.min(list.length,2500);
    for(var i=0;i<max;i++){
      var el=list[i];
      if(!el.dataset.qbDm)process(el,1);
    }
  }
  var timer=null;
  var pending=[];
  var obs=new MutationObserver(function(muts){
    for(var i=0;i<muts.length;i++){
      var added=muts[i].addedNodes;
      for(var j=0;j<added.length;j++){
        if(added[j].nodeType===1)pending.push(added[j]);
      }
    }
    if(!timer&&pending.length){
      timer=setTimeout(function(){
        timer=null;
        var batch=pending.splice(0,40);
        for(var k=0;k<batch.length;k++)scan(batch[k]);
      },180);
    }
  });
  obs.observe(document.documentElement,{childList:true,subtree:true});
  window[KEY]={obs:obs};
  if(document.documentElement)process(document.documentElement,0);
  if(document.body)scan(document.body);
})
""";

    // ---------------------------------------------------------------- state

    private readonly WebView2?[] _paneViews = new WebView2?[5];
    private WebView2? _peekView;
    private string _peekUrl = "";
    private string _lastShortcutKey = "";
    private DateTime _lastShortcutTime = DateTime.MinValue;

    private BrowserTab? _mediaTab;
    private bool _mediaPausedByUser;

    private void WireFeatureUi()
    {
        WireMediaControllerUi();
        WireSearchBrowserFeatures();
        WireSplitDrag();
        WirePinLock();          // MainWindow.PinLock.cs
        AdButton.Click += (s, e) => ToggleAds();
        PauseButton.Click += (s, e) => TogglePauseSite();
        DarkButton.Click += (s, e) => ToggleDarkSite();
        QuickDarkButton.Click += (s, e) => ToggleDarkSite();
        ReaderButton.Click += async (s, e) => { CloseOverlays(); await ToggleReaderAsync(); };
        QuickReaderButton.Click += async (s, e) => await ToggleReaderAsync();
        PickButton.Click += async (s, e) => await StartPickerAsync();
        QuickPickButton.Click += async (s, e) => await StartPickerAsync();
        KeepAwakeButton.Click += (s, e) => ToggleKeepAwake();
        SplitButton.Click += (s, e) => CycleSplit();
        QuickSplitButton.Click += (s, e) => CycleSplit();
        TabLayoutButton.Click += (s, e) =>
        {
            _settings.VerticalTabs = !_settings.VerticalTabs;
            ApplyLayoutState();
            QueueSave();
        };
        SidebarSizeButton.Click += (s, e) =>
        {
            _settings.WideSidebar = !_settings.WideSidebar;
            ApplyLayoutState(animate: true);
            QueueSave();
        };

        PeekCloseButton.Click += (s, e) => CloseOverlays();
        PeekOpenButton.Click += async (s, e) =>
        {
            string u = _peekUrl;
            CloseOverlays();
            if (u.Length > 0) await AddTabAsync(u);
        };

        foreach (var tb in new[] { Pane2UrlBox, Pane3UrlBox, Pane4UrlBox })
            tb.KeyDown += PaneUrl_KeyDown;


        HistoryList.ItemsSource = _historyItems;
        DownloadsList.ItemsSource = _downloadItems;
        HistoryList.MouseDoubleClick += async (s, e) =>
        {
            int idx = HistoryList.SelectedIndex;
            if (idx < 0 || idx >= _historyDisplayUrls.Count) return;
            string url = _historyDisplayUrls[idx];
            CloseOverlays();
            await AddTabAsync(url);
        };
        ClearHistoryBtn.Click += (s, e) =>
        {
            _settings.History.Clear();
            RefreshHistoryAndDownloadsUi();
            QueueSave();
        };
        ReopenClosedTabBtn.Click += async (s, e) =>
        {
            CloseOverlays();
            await ReopenLastClosedTabAsync();
        };
    }

    // ---------------------------------------------------------------- ad blocking & site styles

    // weak keys: a strong set kept every closed or unloaded page (and its tab) alive for the whole session
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<CoreWebView2, object> _adFilterCores = new();

    private void EnsureAdFilter(CoreWebView2 core)
    {
        if (RunFlags.Bench || !_settings.AdsEnabled || _uboActive || _adFilterCores.TryGetValue(core, out _)) return;
        try
        {
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            _adFilterCores.AddOrUpdate(core, true);
        }
        catch { }
    }

    private void ApplyAdFilterToAllTabs()
    {
        foreach (var sp in _spaces.ToList())
            foreach (var tab in sp.Tabs.ToList())
                if (tab.View?.CoreWebView2 is { } core) EnsureAdFilter(core);
    }

    private bool BlockIfAd(CoreWebView2 core, string pageHost, CoreWebView2WebResourceRequestedEventArgs e)
    {
        if (!_settings.AdsEnabled || _uboActive) return false;
        if (pageHost.Length > 0 && _settings.PausedAdSites.Contains(pageHost)) return false;
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document) return false;
        if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out var u)) return false;

        string h = u.Host;
        if (!AdBlocker.IsBlocked(h)) return false;
        if (pageHost.Length > 0 &&
            (string.Equals(h, pageHost, StringComparison.OrdinalIgnoreCase) ||
             h.EndsWith("." + pageHost, StringComparison.OrdinalIgnoreCase)))
            return false;

        e.Response = core.Environment.CreateWebResourceResponse(null, 403, "Blocked", "");
        return true;
    }

    private async Task ApplySiteStylesAsync(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;
        if (core is null || RunFlags.Bench) return;
        string host = UrlUtil.HostOf(tab.Url);
        if (host.Length == 0) return;

        bool ads = _settings.AdsEnabled && !_settings.PausedAdSites.Contains(host);
        var css = new StringBuilder();
        if (ads && !_uboActive) css.Append(AdBlocker.CosmeticCss);
        if (_settings.HiddenSelectorsByHost.TryGetValue(host, out var selectors))
        {
            foreach (string sel in selectors) css.Append(sel).Append("{display:none!important}\n");
        }
        bool wantDark = _settings.DarkSites.Contains(host);
        if (wantDark) css.Append(DarkCss);
        if (_settings.CustomCssByHost.TryGetValue(host, out var customCss) && !string.IsNullOrWhiteSpace(customCss))
            css.Append('\n').Append(customCss).Append('\n');

        string js =
            "(function(){var s=document.getElementById('qb-style');" +
            "if(!s){s=document.createElement('style');s.id='qb-style';(document.head||document.documentElement).appendChild(s);}" +
            "s.textContent=" + JsonSerializer.Serialize(css.ToString()) + ";})();\n" +
            SmartDarkScript + "(" + (wantDark ? "true" : "false") + ");";
        try { await core.ExecuteScriptAsync(js); } catch { }
    }

    private async Task OnNavigationCompletedAsync(BrowserTab tab)
    {
        await ApplySiteStylesAsync(tab);
        if (tab.View.CoreWebView2 is null) return;

        if (tab.Icon is null) _ = FallbackFaviconLaterAsync(tab);   // the page gave no icon: fetch the site's own favicon so the tab shows a logo, not a letter
        QueueSave();
    }

    private static readonly System.Net.Http.HttpClient TabIconHttp = MakeTabIconClient();
    private static readonly Dictionary<string, System.Windows.Media.ImageSource?> TabIconCache = new(StringComparer.OrdinalIgnoreCase);

    private static System.Net.Http.HttpClient MakeTabIconClient()
    {
        var c = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/125.0.0.0 Safari/537.36");
        return c;
    }

    private async Task FallbackFaviconLaterAsync(BrowserTab tab)
    {
        try
        {
            await Task.Delay(1500);   // give the engine's own favicon a moment first
            if (tab.Icon is null) await LoadFallbackFaviconAsync(tab);
        }
        catch { }
    }

    /// <summary>Asks the site itself for /favicon.ico (nothing is sent to a third party). Remembered per site for the session.</summary>
    private async Task LoadFallbackFaviconAsync(BrowserTab tab)
    {
        try
        {
            if (tab.IsPrivate || tab.Icon != null) return;
            string host = UrlUtil.HostOf(tab.Url);
            if (host.Length == 0) return;
            if (TabIconCache.TryGetValue(host, out var cached))
            {
                if (cached != null) tab.Icon = cached;
                return;
            }
            System.Windows.Media.ImageSource? found = null;
            var candidates = new List<string> { $"https://{host}/favicon.ico" };
            if (!host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) candidates.Add($"https://www.{host}/favicon.ico");
            foreach (string uri in candidates)
            {
                try
                {
                    using var resp = await TabIconHttp.GetAsync(uri);
                    if (!resp.IsSuccessStatusCode) continue;
                    byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
                    if (bytes.Length < 64) continue;
                    using var ms = new MemoryStream(bytes);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                    if (bmp.PixelWidth <= 0 || bmp.PixelHeight <= 0) continue;
                    bmp.Freeze();
                    found = bmp;
                    break;
                }
                catch { /* try the next address */ }
            }
            TabIconCache[host] = found;
            if (found != null && tab.Icon is null) tab.Icon = found;
        }
        catch { /* the letter stays; icons are cosmetic */ }
    }

    private async Task UpdateFaviconAsync(BrowserTab tab)
    {
        var core = tab.View.CoreWebView2;
        if (core is null) return;
        try
        {
            using Stream? stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream is null) { await LoadFallbackFaviconAsync(tab); return; }

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();

            tab.Icon = bmp;
            string host = UrlUtil.HostOf(tab.Url);
            foreach (var pin in _pins)
                if (pin.LiveTab == tab || (host.Length > 0 && UrlUtil.HostOf(pin.Url) == host))
                    pin.Icon = bmp;
            if (tab == _mediaTab) UpdateMediaControllerUi();
        }
        catch
        {
            // favicon is cosmetic
        }
    }

    private void ToggleAds()
    {
        _settings.AdsEnabled = !_settings.AdsEnabled;
        ApplyAdFilterToAllTabs();
        _settings.PreventCrossSiteTracking = _settings.AdsEnabled;
        _loadingUi = true;
        PreventCrossSiteTrackingCheck.IsChecked = _settings.AdsEnabled;
        _loadingUi = false;
        if (_active != null) _ = ApplySiteStylesAsync(_active);
        UpdateToolbarState();
        QueueSave();
    }

    private void TogglePauseSite()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (!_settings.PausedAdSites.Remove(host)) _settings.PausedAdSites.Add(host);
        if (_active != null) _ = ApplySiteStylesAsync(_active);
        UpdateToolbarState();
        QueueSave();
    }

    private void ToggleDarkSite()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (!_settings.DarkSites.Remove(host)) _settings.DarkSites.Add(host);
        foreach (var sp in _spaces)
            foreach (var t in sp.Tabs)
                if (UrlUtil.HostOf(t.Url) == host) _ = ApplySiteStylesAsync(t);
        foreach (var pin in AllPinnedSites())
            if (pin.LiveTab != null && UrlUtil.HostOf(pin.LiveTab.Url) == host) _ = ApplySiteStylesAsync(pin.LiveTab);
        UpdateToolbarState();
        QueueSave();
    }

    private void ToggleKeepAwake()
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (!_settings.KeepAwakeSites.Remove(host)) _settings.KeepAwakeSites.Add(host);
        UpdateToolbarState();
        QueueSave();
    }

    private async Task ToggleReaderAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        try { await core.ExecuteScriptAsync(ReaderScript); } catch { }
    }

    private async Task StartPickerAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        CloseOverlays();
        ShowToast("Click any element to hide · Esc cancels");
        try { await core.ExecuteScriptAsync(PickerScript); } catch { }
    }

    private void AddHiddenSelector(string host, string selector)
    {
        if (host.Length == 0 || selector.Length == 0) return;
        if (!_settings.HiddenSelectorsByHost.TryGetValue(host, out var list))
        {
            list = new List<string>();
            _settings.HiddenSelectorsByHost[host] = list;
        }
        if (!list.Contains(selector)) list.Add(selector);
        QueueSave();
        if (_active != null) _ = ApplySiteStylesAsync(_active);
        ShowToast("Hidden on this site", () => UndoHiddenSelector(host, selector));
    }

    private void UndoHiddenSelector(string host, string selector)
    {
        if (_settings.HiddenSelectorsByHost.TryGetValue(host, out var list) && list.Remove(selector))
        {
            if (list.Count == 0) _settings.HiddenSelectorsByHost.Remove(host);
            QueueSave();
            if (_active != null) _ = ApplySiteStylesAsync(_active);
        }
    }

    private void RestoreHidden_Click(object sender, RoutedEventArgs e)
    {
        string host = UrlUtil.HostOf(_active?.Url);
        if (host.Length == 0) return;
        if (_settings.HiddenSelectorsByHost.Remove(host))
        {
            QueueSave();
            if (_active != null) _ = ApplySiteStylesAsync(_active);
            ShowToast("Restored hidden elements");
        }
    }

    // ---------------------------------------------------------------- messages from pages

    private static string Prop(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private void OnWebMessage(BrowserTab tab, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            string? json = e.TryGetWebMessageAsString();
            if (string.IsNullOrEmpty(json)) return;

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string type = Prop(root, "type");
            if (type.StartsWith("history.", StringComparison.Ordinal))
            {
                if (IsHistoryUrl(e.Source)) OnHistoryMessage(tab, type, root);   // no web page may read or delete history
                return;
            }
            switch (type)
            {
                case "hide":
                    AddHiddenSelector(UrlUtil.HostOf(tab.Url), Prop(root, "selector"));
                    break;
                case "peek":
                    if (tab == _active) _ = ShowPeekAsync(Prop(root, "url"));
                    break;
                case "key":
                    if (tab == _active)
                    {
                        bool shift = root.TryGetProperty("shift", out var sh) && sh.ValueKind == JsonValueKind.True;
                        HandleShortcut(Prop(root, "key"), shift);
                    }
                    break;
                case "viz":
                    if (tab == _vizTab) OnVizFrame(root);
                    break;
                case "gesture":
                    if (tab == _active) HandleGesture(Prop(root, "seq"));
                    break;
                case "esc":
                    if (_kioskActive && tab == _active) KioskEscape();
                    break;
                case "caret":
                    if (tab == _active) ToggleCaretBrowsing();
                    break;
                case "swipe":
                    if (tab == _active && !AnyOverlayOpen()) OnSwipeDelta(1, SwipeDx(root));
                    break;
                case "nav":
                    if (tab == _active && !AnyOverlayOpen())
                    {
                        int ndir = root.TryGetProperty("dir", out var nd) && nd.ValueKind == JsonValueKind.Number ? nd.GetInt32() : 1;
                        HandleNavSwipe(1, ndir);   // one swipe = back / forward
                    }
                    break;
                case "space":
                    if (tab == _active && _settings.HoldSwipeForHistory)
                    {
                        var now = DateTime.UtcNow;
                        if ((now - _lastSwipe).TotalMilliseconds > 450)
                        {
                            _lastSwipe = now;
                            int dir = root.TryGetProperty("dir", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 1;
                            _ = SwitchSpaceByAsync(dir >= 0 ? 1 : -1);
                        }
                    }
                    break;
                case "ext.install":
                    {
                        string extId = Prop(root, "id");
                        string extStore = Prop(root, "store");
                        if (string.IsNullOrWhiteSpace(extStore)) extStore = "chrome";
                        if (extId.Length > 0)
                        {
                            if (ExtensionStore.Load().Any(x => x.Id == extId))
                                OpenExtensionsWindow();
                            else
                                _ = InstallFromStorePageAsync(extId, extStore);
                        }
                    }
                    break;
            }
        }
        catch
        {
            // ignore malformed messages
        }
    }

    // ---------------------------------------------------------------- link peek

    private async Task ShowPeekAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || (u.Scheme != "http" && u.Scheme != "https")) return;

        ClosePeekView();
        _peekUrl = u.AbsoluteUri;
        PeekUrlText.Text = _peekUrl;
        ShowOverlay(PeekOverlay);

        var view = new WebView2();
        _peekView = view;
        PeekHost.Children.Add(view);
        try
        {
            var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? "Default");
            await view.EnsureCoreWebView2Async(env);
            if (_peekView != view) return;
            var core = view.CoreWebView2;
            core.NewWindowRequested += (s, e) =>
            {
                e.Handled = true;
                if (!string.IsNullOrEmpty(e.Uri)) core.Navigate(e.Uri);
            };
            core.Navigate(_peekUrl);
        }
        catch
        {
            // peek is optional
        }
    }

    private void ClosePeekView()
    {
        if (_peekView is null) return;
        PeekHost.Children.Remove(_peekView);
        KillView(_peekView);
        _peekView = null;
    }

    // ---------------------------------------------------------------- split screen & popups

    // split view: MainWindow.Split.cs (layout tree), MainWindow.SplitDrag.cs (drag a tab onto the page)

    private static bool IsAuthPopupUri(string? uri)
    {
        if (string.IsNullOrEmpty(uri)) return false;
        string lower = uri.ToLowerInvariant();
        return lower.Contains("://accounts.google.com")
            || lower.Contains("://login.microsoftonline.com")
            || lower.Contains("://appleid.apple.com")
            || lower.Contains("://github.com/login/oauth")
            || lower.Contains("/__/auth/handler")
            || lower.Contains("/oauth/")
            || lower.Contains("/oauth2/");
    }

    private static bool IsLinkedPopupRequest(CoreWebView2NewWindowRequestedEventArgs e)
    {
        var wf = e.WindowFeatures;
        if (wf.HasSize || wf.HasPosition) return true;
        if (!wf.ShouldDisplayMenuBar || !wf.ShouldDisplayToolbar || !wf.ShouldDisplayStatus) return true;
        if (string.IsNullOrEmpty(e.Uri) || e.Uri.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return true;
        return IsAuthPopupUri(e.Uri);
    }

    /// <summary>
    /// Opens a script popup as a small window whose WebView2 is connected to the opener (e.NewWindow), so
    /// OAuth sign-ins ("Continue with Google") can talk back to the page and call window.close().
    /// Same environment (profile) as the opener is mandatory for the link to work.
    /// </summary>
    private async Task OpenLinkedPopupAsync(CoreWebView2NewWindowRequestedEventArgs e, string spaceName, CoreWebView2? openerCore = null, bool isPrivate = false)
    {
        var deferral = e.GetDeferral();
        Window? win = null;
        try
        {
            var f = e.WindowFeatures;
            int w = f.HasSize && f.Width > 200 ? (int)Math.Min(f.Width, 1000) : 520;
            int h = f.HasSize && f.Height > 200 ? (int)Math.Min(f.Height, 850) : 680;
            var wv = new WebView2();
            win = new Window
            {
                Title = "Lemnis",
                Width = w,
                Height = h,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = this,
                Background = (Brush)FindResource("PrimaryBrush"),
                Icon = Icon,
                Content = wv
            };
            var popup = win;
            popup.Closed += (_, _) => { try { wv.Dispose(); } catch { } };
            // Show before EnsureCoreWebView2Async so the WPF window HWND exists when WebView2 initializes.
            popup.Show();

            var env = openerCore?.Environment ?? await GetEnvironmentForSpaceAsync(spaceName);
            if (isPrivate)
            {
                var opts = env.CreateCoreWebView2ControllerOptions();
                opts.IsInPrivateModeEnabled = true;
                await wv.EnsureCoreWebView2Async(env, opts);
            }
            else
            {
                await wv.EnsureCoreWebView2Async(env);
            }
            var pc = wv.CoreWebView2;
            pc.DocumentTitleChanged += (_, _) => { try { popup.Title = pc.DocumentTitle; } catch { } };
            pc.WindowCloseRequested += (_, _) => { try { popup.Close(); } catch { } };   // window.close() after sign-in
            pc.DownloadStarting += (_, de) => HandleDownloadStarting(de);
            pc.NewWindowRequested += (_, ne) =>
            {
                if (IsLinkedPopupRequest(ne))
                {
                    _ = OpenLinkedPopupAsync(ne, spaceName, pc, isPrivate);
                    return;
                }
                ne.Handled = true;
                if (!string.IsNullOrEmpty(ne.Uri)) _ = AddTabAsync(ne.Uri, spaceName, true);
            };

            e.NewWindow = pc;
            e.Handled = true;
            popup.Activate();
        }
        catch
        {
            // could not build the linked popup: fall back to a normal tab so the click is not lost
            e.Handled = true;
            try { win?.Close(); } catch { }
            if (!string.IsNullOrEmpty(e.Uri)) _ = AddTabAsync(e.Uri, spaceName, true);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private async void OpenPopupWindow(string uri, CoreWebView2WindowFeatures features)
    {
        int w = features.HasSize && features.Width > 200 ? (int)Math.Min(features.Width, 1000) : 540;
        int h = features.HasSize && features.Height > 200 ? (int)Math.Min(features.Height, 850) : 640;
        var win = new Window
        {
            Title = "Lemnis",
            Width = w,
            Height = h,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Background = (Brush)FindResource("PrimaryBrush"),
            Icon = Icon
        };
        var wv = new WebView2();
        win.Content = wv;
        win.Closed += (_, _) => { try { wv.Dispose(); } catch { } };
        win.Show();
        try
        {
            var env = await GetEnvironmentForSpaceAsync(_current?.Name ?? "Default");
            await wv.EnsureCoreWebView2Async(env);
            wv.CoreWebView2.DocumentTitleChanged += (_, _) => win.Title = wv.CoreWebView2.DocumentTitle;
            wv.CoreWebView2.Navigate(uri);
        }
        catch { }
    }

    // ---------------------------------------------------------------- idle suspension

    // ---------------------------------------------------------------- pins & shortcuts

    private static bool SameSite(string a, string b)
    {
        string ha = UrlUtil.HostOf(a);
        return ha.Length > 0 && ha == UrlUtil.HostOf(b);
    }

    private async void PinRemove_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PinnedSite pin) return;
        if (pin.LiveTab != null)
            await CloseTabAsync(pin.LiveTab);
        _pins.Remove(pin);
        SyncPinsToCurrentSpace();
        SaveNow();
    }

    private async void PinUnload_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PinnedSite pin && pin.LiveTab != null)
            await CloseTabAsync(pin.LiveTab);
    }

    private async void PinUnpinToTab_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is PinnedSite pin)
            await UnpinSiteToRegularTabAsync(pin);
    }

    private async void TabContextPin_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t)
            await PinTabAsync(t);
    }

    private async void TabContextDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t && !string.IsNullOrWhiteSpace(t.Url))
            await AddTabAsync(t.Url);
    }

    private async void TabContextClose_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BrowserTab t)
            await CloseTabAsync(t);
    }

    private async Task PinTabAsync(BrowserTab tab)
    {
        if (UrlUtil.HostOf(tab.Url).Length == 0) return;

        var already = _pins.FirstOrDefault(p => p.LiveTab == tab);
        if (already != null)
        {
            await UnpinSiteToRegularTabAsync(already);
            return;
        }

        var space = _spaces.FirstOrDefault(s => s.Tabs.Contains(tab));
        if (space != null)
        {
            _syncingSelection = true;
            space.Tabs.Remove(tab);
            _syncingSelection = false;
        }

        var pin = new PinnedSite
        {
            Url = tab.Url,
            Title = string.IsNullOrWhiteSpace(tab.Title) ? UrlUtil.HostOf(tab.Url) : tab.Title,
            Icon = tab.Icon,
            LiveTab = tab,
            IsActive = (tab == _active)
        };
        if (pin.Icon is null) pin.LoadIcon();
        _pins.Add(pin);
        SyncPinsToCurrentSpace();

        if (tab == _active)
        {
            _syncingSelection = true;
            TabList.SelectedItem = null;
            TopTabList.SelectedItem = null;
            IconTabList.SelectedItem = null;
            _syncingSelection = false;
        }

        ShowToast("Pinned " + UrlUtil.HostOf(tab.Url));
        SaveNow();
    }

    private async Task UnpinSiteToRegularTabAsync(PinnedSite pin)
    {
        _pins.Remove(pin);
        SyncPinsToCurrentSpace();
        var space = _current ?? _spaces[0];
        if (pin.LiveTab != null)
        {
            var tab = pin.LiveTab;
            pin.LiveTab = null;
            pin.IsActive = false;
            space.Tabs.Add(tab);
            await ActivateTabAsync(tab);
        }
        else if (!string.IsNullOrWhiteSpace(pin.Url))
        {
            await AddTabAsync(pin.Url, space.Name, true);
        }
        ShowToast("Unpinned " + UrlUtil.HostOf(pin.Url));
        SaveNow();
    }

    private void TogglePin()
    {
        if (_active is null || UrlUtil.HostOf(_active.Url).Length == 0) return;
        _ = PinTabAsync(_active);
    }

    /// <summary>Handles a Ctrl-shortcut. Key is a lowercase letter or digit; returns true when handled.</summary>
    private bool HandleShortcut(string key, bool shift)
    {
        if (key == "cleardata") { Dispatcher.BeginInvoke(OpenClearDataDialog); return true; }
        if (!RemapShortcut(ref key, ref shift)) return false;   // MainWindow.Shortcuts.cs
        string id = (shift ? "S+" : "") + key;

        // The same shortcut can arrive from both WPF and the injected page script; ignore the duplicate.
        var now = DateTime.UtcNow;
        bool duplicate = id == _lastShortcutKey && (now - _lastShortcutTime).TotalMilliseconds < 200;
        _lastShortcutKey = id;
        _lastShortcutTime = now;

        switch (id)
        {
            case "l":
                if (duplicate) return true;
                CloseOverlays();
                if (_settings.SidebarVisible && _settings.WideSidebar)
                {
                    ShowAddressPill();
                    AddressBox.Focus();
                    AddressBox.SelectAll();
                }
                else if (CompactAddressHost.Visibility == Visibility.Visible)
                {
                    CompactAddressBox.Focus();
                    CompactAddressBox.SelectAll();
                }
                else
                {
                    if (!_settings.SidebarVisible) ToggleSidebar();
                    if (!_settings.WideSidebar) { _settings.WideSidebar = true; ApplyLayoutState(); QueueSave(); }
                    FocusLater(AddressBox);
                }
                return true;
            case "fullscreen":
                if (!duplicate) ToggleWindowFullscreen();
                return true;
            case "t":
                if (!duplicate) _ = NewTabAsync();
                return true;
            case "S+t":
                if (!duplicate) _ = ReopenLastClosedTabAsync();
                return true;
            case "w":
                if (!duplicate && _active != null) _ = CloseTabAsync(_active);
                return true;
            case "s":
                if (!duplicate) ToggleSidebar();
                return true;
            case "d":
                if (!duplicate) TogglePin();
                return true;
            case "r":
                if (!duplicate) ReloadActive();
                return true;
            case "h":
                if (!duplicate) OpenHistoryTab();
                return true;
            case "1":
            case "2":
            case "3":
            case "4":
            case "5":
            case "6":
            case "7":
            case "8":
            case "9":
                if (!duplicate) _ = SwitchSpaceIndexAsync(int.Parse(key) - 1);
                return true;
            case "=":
            case "+":
                if (!duplicate) _ = AdjustPageZoomAsync(0.1);
                return true;
            case "-":
                if (!duplicate) _ = AdjustPageZoomAsync(-0.1);
                return true;
            case "0":
                if (!duplicate) _ = ResetPageZoomAsync();
                return true;
            case "S+l":
                if (!duplicate) ToggleAds();
                return true;
            case "S+d":
                if (!duplicate) ToggleDarkSite();
                return true;
            case "S+r":
                if (!duplicate) { CloseOverlays(); _ = ToggleReaderAsync(); }
                return true;
            case "S+s":
                if (!duplicate)
                {
                    _settings.VerticalTabs = !_settings.VerticalTabs;
                    ApplyLayoutState(animate: true);
                    QueueSave();
                }
                return true;
            case "S+p":
                if (!duplicate) _ = FloatVideoInTabAsync(_active ?? _mediaTab);
                return true;
            case "n":
                if (!duplicate) OpenNewWindow();   // MainWindow.Windows.cs
                return true;
            case "S+n":
                if (!duplicate) _ = OpenPrivateTabAsync();
                return true;
            case "S+h":
                if (!duplicate) _ = StartPickerAsync();
                return true;
            case "S+c":
                if (!duplicate && !string.IsNullOrEmpty(_active?.Url))
                {
                    try { Clipboard.SetText(_active.Url); ShowToast("Address copied"); } catch { }
                }
                return true;
            case "S+[":
                if (!duplicate) _ = CycleTabAsync(-1);
                return true;
            case "S+]":
                if (!duplicate) _ = CycleTabAsync(1);
                return true;
            case ",":
                if (!duplicate) _ = TryHandleAddressCommandAsync(">settings");
                return true;
            case "S+e":
                if (!duplicate) OpenExtensionsWindow();
                return true;
            case "z":
                if (!duplicate && !(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase))
                    _ = ReopenLastClosedTabAsync();
                return true;
            case "k":
                if (!duplicate) OpenTabSwitcher();
                return true;
            case "S+a":
                if (!duplicate) OpenTabSwitcher();
                return true;
            case "f":
                if (!duplicate) OpenFindBar();
                return true;
            case "p":
                if (!duplicate) PrintActive();
                return true;
            case "u":
                if (!duplicate) _ = ViewSourceAsync();
                return true;
            case "S+f":
                if (!duplicate) _ = FindInAllTabsAsync();
                return true;
            case "S+i":
                if (!duplicate) OpenDevTools();
                return true;
            case "y":
                if (!duplicate && !(Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase)) OpenHistoryTab();
                return true;
            case "S+b":
                if (!duplicate) ToggleBookmark();
                return true;
            case "S+o":
                if (!duplicate) OpenBookmarksPanel();
                return true;
            case "S+j":
                if (!duplicate) OpenDownloadsPanel();
                return true;
            case "S+k":
                if (!duplicate) ToggleKeepAwakeForHost(_active?.Url);
                return true;
            case "S+y":
                if (!duplicate) DuplicateActiveTab();
                return true;
            case "S+v":
                if (!duplicate) PasteAndGo();
                return true;
            case "S+u":
                if (!duplicate) OpenHiddenHerePanel();
                return true;
            case "S+x":
                if (!duplicate) CycleSplit();
                return true;
            case "hardreload":
                if (!duplicate) HardReloadActive();
                return true;
            default:
                return false;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_kioskActive && KioskEscape()) { e.Handled = true; return; }   // MainWindow.Kiosk.cs
            if (SpaceEditPopover.Visibility == Visibility.Visible)
            {
                SpaceEditPopover.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (SpaceColorPopover.Visibility == Visibility.Visible)
            {
                SpaceColorPopover.Visibility = Visibility.Collapsed;
                e.Handled = true;
                return;
            }
            if (AnyOverlayOpen())
            {
                CloseOverlays();
                e.Handled = true;
                return;
            }
        }

        var mods = Keyboard.Modifiers;
        if (e.Key == Key.Delete && mods == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            HandleShortcut("cleardata", true);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F11 && mods == ModifierKeys.None)
        {
            ToggleWindowFullscreen();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F7 && mods == ModifierKeys.None)
        {
            ToggleCaretBrowsing();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F12 && mods == ModifierKeys.None)
        {
            OpenDevTools();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5 && mods == ModifierKeys.None)
        {
            ReloadActive();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.F5 && (mods == ModifierKeys.Control || mods == ModifierKeys.Shift || mods == (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            HardReloadActive();   // reload from origin, ignoring the cache
            e.Handled = true;
            return;
        }
        if ((mods & ModifierKeys.Control) != 0 && (mods & ModifierKeys.Alt) != 0)
        {
            Key ak = e.Key == Key.System ? e.SystemKey : e.Key;
            if (ak == Key.Left) { _ = SwitchSpaceByAsync(-1); e.Handled = true; return; }
            if (ak == Key.Right) { _ = SwitchSpaceByAsync(1); e.Handled = true; return; }
        }
        if ((mods & ModifierKeys.Alt) != 0 && (mods & ModifierKeys.Control) == 0)
        {
            if (e.SystemKey == Key.Left) { GoBackActive(); e.Handled = true; return; }
            if (e.SystemKey == Key.Right) { GoForwardActive(); e.Handled = true; return; }
            if (e.SystemKey == Key.S) { ToggleSidePanel(); e.Handled = true; return; }   // MainWindow.SidePanel.cs
            if (e.SystemKey == Key.V) { ToggleVoiceSearch(); e.Handled = true; return; }   // MainWindow.Voice.cs
            if (e.SystemKey == Key.Home) { GoHome(); e.Handled = true; return; }   // MainWindow.Home.cs
        }

        if ((mods & ModifierKeys.Control) == 0 || (mods & ModifierKeys.Alt) != 0) return;
        bool shift = (mods & ModifierKeys.Shift) != 0;

        Key k = e.Key == Key.System ? e.SystemKey : e.Key;

        if (k == Key.Tab)
        {
            _ = CycleTabAsync(shift ? -1 : 1);
            e.Handled = true;
            return;
        }

        string? name = k switch
        {
            Key.L => "l",
            Key.T => "t",
            Key.W => "w",
            Key.S => "s",
            Key.D => "d",
            Key.A => "a",
            Key.R => "r",
            Key.H => "h",
            Key.P => "p",
            Key.I => "i",
            Key.N => "n",
            Key.E => "e",
            Key.C => "c",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemComma => ",",
            Key.Z => "z",
            Key.K => "k",
            Key.F => "f",
            Key.Y => "y",
            Key.B => "b",
            Key.O => "o",
            Key.J => "j",
            Key.V => "v",
            Key.U => "u",
            Key.X => "x",
            Key.D1 or Key.NumPad1 => "1",
            Key.D2 or Key.NumPad2 => "2",
            Key.D3 or Key.NumPad3 => "3",
            Key.D4 or Key.NumPad4 => "4",
            Key.D5 or Key.NumPad5 => "5",
            Key.D6 or Key.NumPad6 => "6",
            Key.D7 or Key.NumPad7 => "7",
            Key.D8 or Key.NumPad8 => "8",
            Key.D9 or Key.NumPad9 => "9",
            Key.OemPlus or Key.Add => "+",
            Key.OemMinus or Key.Subtract => "-",
            Key.D0 or Key.NumPad0 => "0",
            _ => null,
        };
        if (name is null && shift && k >= Key.A && k <= Key.Z) name = ((char)('a' + (k - Key.A))).ToString();   // custom Ctrl+Shift+letter
        if (name is null) return;
        if (shift && !IsCustomCombo("S+" + name) && name is not ("i" or "a" or "d" or "r" or "t" or "s" or "p" or "n" or "h" or "e" or "c" or "[" or "]" or "b" or "o" or "j" or "k" or "y" or "v" or "u" or "x" or "f")) return;
        if (!shift && name is "b" or "o" or "j" or "v" or "x" or "i") return;   // plain Ctrl+B/O/J/V/U/X stay with the page
        if (!shift && name is "c" or "[" or "]") return; // plain Ctrl+C stays "copy"
        if (!shift && name == "z" && Keyboard.FocusedElement is System.Windows.Controls.Primitives.TextBoxBase) return;
        if (!shift && name == "a") return; // plain Ctrl+A stays "select all"

        if (HandleShortcut(name, shift)) e.Handled = true;
    }

    private async Task CycleTabAsync(int delta)
    {
        if (_current is null || _current.Tabs.Count < 2 || _active is null) return;
        int idx = _current.Tabs.IndexOf(_active);
        if (idx < 0) return;
        int next = ((idx + delta) % _current.Tabs.Count + _current.Tabs.Count) % _current.Tabs.Count;
        CloseOverlays();
        await ActivateTabAsync(_current.Tabs[next]);
    }

    // ---------------------------------------------------------------- extended browser features

    private readonly ObservableCollection<string> _historyItems = new();
    private readonly List<string> _historyDisplayUrls = new();
    private readonly ObservableCollection<string> _downloadItems = new();
    private readonly ObservableCollection<string> _folderItems = new();

    private void InitExtendedFeatures()
    {
        RefreshHistoryAndDownloadsUi();
        RefreshPinFoldersUi();
        InitInfiniteFolders();
        ApplyNewTabWallpaper();
    }

    private void RefreshHistoryAndDownloadsUi()
    {
        try
        {
            _historyItems.Clear();
            _historyDisplayUrls.Clear();
            foreach (var h in _settings.History.TakeLast(80).Reverse())
            {
                _historyItems.Add($"{h.Title} — {h.Url}");
                _historyDisplayUrls.Add(h.Url);
            }

            _downloadItems.Clear();
            foreach (var d in _settings.Downloads.TakeLast(40).Reverse())
                _downloadItems.Add($"{d.FileName} ({d.Status}) — {d.Url}");
        }
        catch { }
    }

    private void RefreshPinFoldersUi()
    {
        try
        {
            _folderItems.Clear();
            foreach (var f in _settings.PinFolders)
            {
                if (IsInfinite(f))
                {
                    string state = !string.IsNullOrEmpty(f.LastError) ? "⚠ " + f.LastError
                        : f.UnreadCount + " unread of " + f.VisibleCount;
                    _folderItems.Add($"∞ {f.Name}  ·  {state}  ·  {f.FeedUrl}");
                }
                else
                    _folderItems.Add($"[Folder] {f.Name}");
            }
        }
        catch { }
    }

    private void RecordHistory(string? title, string? url)
    {
        if (_active?.IsPrivate == true) return;
        RecordHistoryCore(title, url);
    }

    /// <summary>Adds a history entry without the private-tab check (extra windows call this, MainWindow.Windows.cs).</summary>
    private void RecordHistoryCore(string? title, string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase) || IsHistoryUrl(url)) return;
        var last = _settings.History.LastOrDefault();
        if (last != null && string.Equals(last.Url, url, StringComparison.OrdinalIgnoreCase)
            && (DateTime.Now - last.VisitedAt).TotalSeconds < 5)
            return;

        _settings.History.Add(new HistoryEntry
        {
            Title = string.IsNullOrWhiteSpace(title) ? url : title,
            Url = url,
            VisitedAt = DateTime.Now
        });
        if (_settings.History.Count > 5000)
            _settings.History.RemoveRange(0, _settings.History.Count - 5000);
        RefreshHistoryAndDownloadsUi();
        QueueSave();
    }

    public void PushClosedTabUrl(string? url)
    {
        if (_active?.IsPrivate == true) return;
        if (string.IsNullOrWhiteSpace(url) || url.StartsWith("about:", StringComparison.OrdinalIgnoreCase)) return;
        _settings.ClosedTabStack.Add(url);
        if (_settings.ClosedTabStack.Count > 30)
            _settings.ClosedTabStack.RemoveAt(0);
    }

    public async Task ReopenLastClosedTabAsync()
    {
        if (_settings.ClosedTabStack.Count == 0) return;
        string url = _settings.ClosedTabStack[^1];
        _settings.ClosedTabStack.RemoveAt(_settings.ClosedTabStack.Count - 1);
        await AddTabAsync(url);
    }

    public async Task ExportPageMarkdownAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        const string js = """
        (() => {
          const title = document.title || 'Page';
          const main = document.querySelector('article, main, [role="main"]') || document.body;
          const lines = ['# ' + title, ''];
          const nodes = main ? main.querySelectorAll('h1, h2, h3, p, li, pre, blockquote') : [];
          for (const el of nodes) {
            const t = (el.innerText || '').trim();
            if (!t) continue;
            const tag = el.tagName.toLowerCase();
            if (tag === 'h1') lines.push('# ' + t, '');
            else if (tag === 'h2') lines.push('## ' + t, '');
            else if (tag === 'h3') lines.push('### ' + t, '');
            else if (tag === 'li') lines.push('- ' + t);
            else if (tag === 'blockquote') lines.push('> ' + t, '');
            else if (tag === 'pre') lines.push('```', t, '```', '');
            else lines.push(t, '');
          }
          return lines.join('\n');
        })();
        """;
        try
        {
            string rawJson = await core.ExecuteScriptAsync(js);
            string md = JsonSerializer.Deserialize<string>(rawJson) ?? "";
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Lemnis Notes");
            Directory.CreateDirectory(folder);
            string safe = string.Concat((_active?.Title ?? "page").Where(c => !Path.GetInvalidFileNameChars().Contains(c)));
            if (string.IsNullOrWhiteSpace(safe)) safe = "page";
            string file = Path.Combine(folder, safe + ".md");
            File.WriteAllText(file, md, Encoding.UTF8);
            Clipboard.SetText(md);
            MessageBox.Show(this, $"Saved Markdown and copied to clipboard:\n{file}", "Markdown Export", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not export Markdown: " + ex.Message, "Lemnis", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public async Task CapturePageSnapshotAsync()
    {
        var core = _active?.View.CoreWebView2;
        if (core is null) return;
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Lemnis Captures");
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, $"capture_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            using var fs = File.OpenWrite(file);
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
            MessageBox.Show(this, $"Saved page screenshot:\n{file}", "Capture Page", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Capture failed: " + ex.Message, "Lemnis", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    public async Task AdjustPageZoomAsync(double delta)
    {
        if (_active is null) return;
        string host = UrlUtil.HostOf(_active.Url);
        double current = host.Length > 0 && _settings.PageZoomByHost.TryGetValue(host, out var z) ? z : 1.0;
        double next = Math.Clamp(Math.Round((current + delta) * 100.0) / 100.0, 0.25, 3.0);
        if (host.Length > 0) _settings.PageZoomByHost[host] = next;
        if (_active.View.CoreWebView2 != null) _active.View.ZoomFactor = next;
        ShowToast($"Zoom {(int)Math.Round(next * 100)}%");
        QueueSave();
        await Task.CompletedTask;
    }

    public async Task ResetPageZoomAsync()
    {
        if (_active is null) return;
        string host = UrlUtil.HostOf(_active.Url);
        if (host.Length > 0) _settings.PageZoomByHost.Remove(host);
        if (_active.View.CoreWebView2 != null) _active.View.ZoomFactor = 1.0;
        ShowToast("Zoom 100%");
        QueueSave();
        await Task.CompletedTask;
    }

    public void ApplySavedZoom(BrowserTab tab)
    {
        string host = UrlUtil.HostOf(tab.Url);
        if (host.Length > 0 && _settings.PageZoomByHost.TryGetValue(host, out var z))
            tab.View.ZoomFactor = Math.Clamp(z, 0.25, 3.0);
        else
            tab.View.ZoomFactor = 1.0;
    }

    public void ApplyNewTabWallpaper()
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(_settings.NewTabWallpaperUrl) && File.Exists(_settings.NewTabWallpaperUrl))
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(_settings.NewTabWallpaperUrl, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                Application.Current.Resources["NewTabWallpaperBrush"] = new ImageBrush(bmp) { Stretch = Stretch.UniformToFill, Opacity = 1.0 };
                ClearBgButton.Visibility = Visibility.Visible;
                SettingsClearBgBtn.Visibility = Visibility.Visible;
                WallpaperInfoText.Text = Path.GetFileName(_settings.NewTabWallpaperUrl);
            }
            else
            {
                Application.Current.Resources["NewTabWallpaperBrush"] = Brushes.Transparent;
                ClearBgButton.Visibility = Visibility.Collapsed;
                SettingsClearBgBtn.Visibility = Visibility.Collapsed;
                WallpaperInfoText.Text = "No custom image selected";
            }
        }
        catch { }
    }

    public void ClearNewTabWallpaper()
    {
        _settings.NewTabWallpaperUrl = "";
        ApplyNewTabWallpaper();
        QueueSave();
    }

    public void PickNewTabWallpaper()
    {
        try
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Choose background image",
                Filter = "Image files (*.png;*.jpg;*.jpeg;*.webp;*.bmp)|*.png;*.jpg;*.jpeg;*.webp;*.bmp|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) == true)
            {
                _settings.NewTabWallpaperUrl = dlg.FileName;
                ApplyNewTabWallpaper();
                QueueSave();
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "Could not load background image: " + ex.Message, "Lemnis", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ---------------------------------------------------------------- Zen-style media controller

    private void WireMediaControllerUi()
    {
        BuildMediaVisualizer();
        BuildDynamicIsland();   // MainWindow.Island.cs: the notch + hover controller replace the sidebar card
        MediaDismissBtn.Click += (_, _) =>
        {
            _mediaTab = null;
            _mediaPausedByUser = false;
            UpdateMediaControllerUi();
        };
        MediaJumpBtn.Click += async (_, _) => await JumpToMediaTabAsync();
        MediaPlayPauseBtn.Click += async (_, _) => await ToggleMediaPlayPauseAsync();
        IconMediaBtn.Click += async (_, _) => await ToggleMediaPlayPauseAsync();
        IconMediaBtn.MouseRightButtonUp += (_, _) => ToggleMediaMute();
        MediaPrevBtn.Click += async (_, _) => await MediaStepTrackAsync(-1);
        MediaNextBtn.Click += async (_, _) => await MediaStepTrackAsync(1);
        MediaMuteBtn.Click += (_, _) => ToggleMediaMute();
    }

    private IEnumerable<BrowserTab> AllLiveTabs() =>
        _spaces.SelectMany(s => s.Tabs).Concat(AllPinnedSites().Select(p => p.LiveTab).OfType<BrowserTab>());

    private void OnTabAudioChanged(BrowserTab tab)
    {
        if (tab.IsPlayingAudio)
        {
            _mediaTab = tab;
            _mediaPausedByUser = false;
        }
        else if (tab == _mediaTab && !_mediaPausedByUser)
        {
            var other = AllLiveTabs().FirstOrDefault(t => t != tab && t.IsPlayingAudio);
            if (other != null) _mediaTab = other;
        }
        if (!tab.IsPlayingAudio) StartMediaGrace();
        UpdateMediaControllerUi();
    }

    private void OnMediaTabClosed()
    {
        _mediaTab = AllLiveTabs().FirstOrDefault(t => t.IsPlayingAudio);
        _mediaPausedByUser = false;
        UpdateMediaControllerUi();
    }

    private void UpdateMediaControllerUi()
    {
        // You are looking at the playing tab: if some OTHER tab is making sound, the card follows that one instead.
        if (_mediaTab != null && _mediaTab == _active)
        {
            var elsewhere = AllLiveTabs().FirstOrDefault(t => t != _active && t.IsPlayingAudio);
            if (elsewhere != null)
            {
                _mediaTab = elsewhere;
                _mediaPausedByUser = false;
            }
        }

        // The dynamic island shows for any tab that is playing (also the one you are on), while it plays, is paused from the island, or just stopped.
        var tab = _mediaTab;
        bool show = tab != null && (tab.IsPlayingAudio || _mediaPausedByUser || DateTime.UtcNow < _mediaGraceUntil);
        if (tab is null || !show)
        {
            _islandHasMedia = false;
            RefreshIsland();
            IconMediaBtn.Visibility = Visibility.Collapsed;
            SyncMediaVisualizer(false);
            return;
        }

        _islandHasMedia = true;
        IconMediaBtn.Visibility = Visibility.Collapsed;   // media lives in the dynamic island only
        SyncMediaVisualizer(false);   // the little equalizer is gone

        MediaTitleText.Text = string.IsNullOrWhiteSpace(tab.Title) ? "Playing media" : tab.Title;
        UpdateIslandPill(tab);
        RefreshIsland();
        string host = UrlUtil.HostOf(tab.Url);
        MediaHostText.Text = string.IsNullOrEmpty(host) ? tab.SpaceName : host;

        if (tab.Icon != null)
        {
            MediaFaviconImg.Source = tab.Icon;
            MediaFaviconImg.Visibility = Visibility.Visible;
            MediaLetterText.Visibility = Visibility.Collapsed;
        }
        else
        {
            MediaFaviconImg.Source = null;
            MediaFaviconImg.Visibility = Visibility.Collapsed;
            MediaLetterText.Text = tab.Letter == "·" ? "♫" : tab.Letter;
            MediaLetterText.Visibility = Visibility.Visible;
        }

        bool isPlaying = tab.IsPlayingAudio && !_mediaPausedByUser;
        string playGlyph = isPlaying ? "⏸" : "▶";
        MediaPlayPauseBtn.Content = playGlyph;
        IconMediaBtn.Content = playGlyph;
        IconMediaBtn.ToolTip = $"{MediaTitleText.Text} ({(isPlaying ? "Click to pause" : "Click to play")}, right-click to mute)";

        bool muted = tab.IsMuted || (tab.View.CoreWebView2?.IsMuted ?? false);
        MediaMuteBtn.Content = muted ? "🔇" : "🔊";
    }

    private async Task JumpToMediaTabAsync()
    {
        if (_mediaTab is null) return;
        CloseOverlays();
        var sp = _spaces.FirstOrDefault(s => s.Tabs.Contains(_mediaTab));
        if (sp is null)
        {
            // Pinned live tab
            await ActivateTabAsync(_mediaTab);
            return;
        }
        if (_current != sp)
        {
            sp.ActiveIndex = sp.Tabs.IndexOf(_mediaTab);
            await SwitchSpaceAsync(sp);
        }
        else
        {
            await ActivateTabAsync(_mediaTab);
        }
    }

    private async Task ToggleMediaPlayPauseAsync()
    {
        var core = _mediaTab?.View.CoreWebView2;
        if (core is null) return;
        const string js = """
        (() => {
          const media = Array.from(document.querySelectorAll('video, audio'))
            .sort((a, b) => (b.paused ? 0 : 1) - (a.paused ? 0 : 1))[0];
          if (media) {
            if (media.paused) { media.play(); return 'playing'; }
            media.pause();
            return 'paused';
          }
          const btn = document.querySelector('.ytp-play-button, [data-testid="control-button-playpause"], [aria-label="Pause" i], [aria-label="Play" i]');
          if (btn) { btn.click(); return 'toggled'; }
          return 'none';
        })();
        """;
        try
        {
            string res = await core.ExecuteScriptAsync(js);
            if (res.Contains("paused")) _mediaPausedByUser = true;
            else if (res.Contains("playing")) _mediaPausedByUser = false;
            else _mediaPausedByUser = !_mediaPausedByUser;
            UpdateMediaControllerUi();
        }
        catch { }
    }

    private async Task MediaStepTrackAsync(int dir)
    {
        var core = _mediaTab?.View.CoreWebView2;
        if (core is null) return;
        string js = dir < 0
            ? """
              (() => {
                const isClickable = el => el && el.offsetParent !== null && !el.disabled && el.getAttribute('aria-disabled') !== 'true';
                const selectors = [
                  '#navigation-button-up button',
                  'ytmusic-player-bar .previous-button',
                  '.ytp-prev-button',
                  '[data-testid="control-button-skip-back"]',
                  'button[aria-label*="Previous" i]',
                  'button[title*="Previous" i]',
                  '[role="button"][aria-label*="Previous" i]',
                  '[aria-label*="Prev track" i]'
                ];
                for (const sel of selectors) {
                  const list = document.querySelectorAll(sel);
                  for (const btn of list) {
                    if (isClickable(btn)) { btn.click(); return 'clicked'; }
                  }
                }
                const media = Array.from(document.querySelectorAll('video, audio'))
                  .filter(m => !isNaN(m.duration) || !m.paused)
                  .sort((a, b) => (b.paused ? 0 : 1) - (a.paused ? 0 : 1) || ((b.duration || 0) - (a.duration || 0)))[0];
                if (media) {
                  media.currentTime = media.currentTime > 5 ? 0 : Math.max(0, media.currentTime - 10);
                  return 'seeked';
                }
                return 'none';
              })();
              """
            : """
              (() => {
                const isClickable = el => el && el.offsetParent !== null && !el.disabled && el.getAttribute('aria-disabled') !== 'true';
                const selectors = [
                  '#navigation-button-down button',
                  'ytmusic-player-bar .next-button',
                  '.ytp-next-button',
                  '[data-testid="control-button-skip-forward"]',
                  'button[aria-label*="Next" i]',
                  'button[title*="Next" i]',
                  '[role="button"][aria-label*="Next" i]',
                  '[aria-label*="Next track" i]'
                ];
                for (const sel of selectors) {
                  const list = document.querySelectorAll(sel);
                  for (const btn of list) {
                    if (isClickable(btn)) { btn.click(); return 'clicked'; }
                  }
                }
                const media = Array.from(document.querySelectorAll('video, audio'))
                  .filter(m => !isNaN(m.duration) || !m.paused)
                  .sort((a, b) => (b.paused ? 0 : 1) - (a.paused ? 0 : 1) || ((b.duration || 0) - (a.duration || 0)))[0];
                if (media) {
                  const dur = isFinite(media.duration) ? media.duration : media.currentTime + 10;
                  media.currentTime = Math.min(dur, media.currentTime + 10);
                  return 'seeked';
                }
                return 'none';
              })();
              """;
        try { await core.ExecuteScriptAsync(js); } catch { }
    }

    private void TabContextMute_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BrowserTab tab) return;
        var core = tab.View.CoreWebView2;
        bool mute = !tab.IsMuted;
        tab.IsMuted = mute;
        if (core != null) core.IsMuted = mute;
        if (tab == _mediaTab) UpdateMediaControllerUi();
        ShowToast(mute ? "Tab muted" : "Tab unmuted");
    }

    private void ToggleMediaMute()
    {
        var core = _mediaTab?.View.CoreWebView2;
        if (core is null || _mediaTab is null) return;
        core.IsMuted = !core.IsMuted;
        _mediaTab.IsMuted = core.IsMuted;
        UpdateMediaControllerUi();
    }
}

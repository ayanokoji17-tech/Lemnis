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
      ? (k === 'a' || k === 'd' || k === 'r' || k === 't' || k === 's' || k === 'p' || k === 'n' || k === 'h' || k === 'e' || k === 'c' || k === '[' || k === ']' || k === 'b' || k === 'o' || k === 'j' || k === 'k' || k === 'u' || k === 'x' || k === 'l' || k === 'm' || (k === 'y' && !anyField) || (k === 'v' && !anyField))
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
    if (de) {
      var rootOverflow = getComputedStyle(de).overflowX;
      var bodyOverflow = document.body ? getComputedStyle(document.body).overflowX : '';
      if ((rootOverflow === 'auto' || rootOverflow === 'scroll' || bodyOverflow === 'auto' || bodyOverflow === 'scroll')
          && de.scrollWidth > de.clientWidth + 1) {
        if (dx < 0 && de.scrollLeft > 0) return true;
        if (dx > 0 && de.scrollLeft + de.clientWidth < de.scrollWidth - 1) return true;
      }
    }
    return false;
  }
  function __qbIsField(t) {
    var tn = ((t && t.tagName) || '').toLowerCase();
    return tn === 'input' || tn === 'textarea' || tn === 'select' || !!(t && t.isContentEditable);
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
    // Keep native horizontal scrollers and editable fields usable; other swipes can navigate browser history.
    if (__qbIsField(e.target) || __qbCanScrollX(e.target, e.deltaX)) { __qbNavBlocked = true; return; }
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
    if (__qbIsField(t) || __qbCanScrollX(t, -dx)) return;
    post({ type: 'nav', dir: dx < 0 ? 1 : -1 });   // finger moves right = back
  }, { passive: true, capture: true });

})();
""";

    private const string ReaderScriptTemplate = """
(function () {
  var CFG = __READER_CFG__;
  var id = 'qb-reader';
  var ex = document.getElementById(id);
  if (ex) {
    if (window.__qbReaderKey) document.removeEventListener('keydown', window.__qbReaderKey, true);
    ex.remove();
    document.documentElement.style.overflow = '';
    return 'off';
  }
  var themes = {
    Paper: { bg: '#faf7f0', fg: '#1b1b1b', bar: '#f1ece1', border: '#ddd5c5' },
    White: { bg: '#ffffff', fg: '#1a1a1a', bar: '#f4f4f5', border: '#e2e2e5' },
    Sepia: { bg: '#f4ecd8', fg: '#3b2f20', bar: '#eadfc6', border: '#d6c8a8' },
    Dark:  { bg: '#16181d', fg: '#e4e6eb', bar: '#22252d', border: '#343844' }
  };
  var src = document.querySelector('article') || document.querySelector('main') || document.body;
  var o = document.createElement('div');
  o.id = id;
  var bar = document.createElement('div');
  bar.style.cssText = 'position:sticky;top:0;z-index:2;display:flex;flex-wrap:wrap;align-items:center;gap:8px;padding:10px 18px;font:13px system-ui,sans-serif;box-shadow:0 1px 0 rgba(0,0,0,0.08);';
  var w = document.createElement('div');
  var h = document.createElement('h1');
  h.textContent = document.title;
  h.style.cssText = 'font-size:1.8em;line-height:1.15;margin:0 0 24px;font-weight:bold;';
  w.appendChild(h);
  var parts = src.querySelectorAll('p,h2,h3,h4,li,blockquote,pre,img');
  var count = 0;
  parts.forEach(function (n) {
    if (count > 1500 || n.closest('#qb-reader')) return;
    var tag = n.tagName.toLowerCase();
    if (tag === 'img') {
      if (!n.src || n.width < 80) return;
      var i = document.createElement('img');
      i.src = n.src;
      i.alt = n.alt || '';
      i.style.cssText = 'max-width:100%;height:auto;display:block;margin:20px 0;border-radius:8px;';
      w.appendChild(i);
      count++;
      return;
    }
    var t = (n.textContent || '').trim();
    if (t.length < 2) return;
    var c = document.createElement(tag === 'li' ? 'p' : tag);
    c.textContent = t;
    c.style.margin = '0 0 1em';
    w.appendChild(c);
    count++;
  });
  function save() {
    try { chrome.webview.postMessage({ type: 'readerPrefs', fontSize: CFG.fontSize, fontFamily: CFG.fontFamily, theme: CFG.theme, width: CFG.width }); } catch (e) {}
  }
  function apply() {
    var th = themes[CFG.theme] || themes.Paper;
    o.style.cssText = 'position:fixed;top:0;left:0;right:0;bottom:0;z-index:2147483647;background:' + th.bg + ';color:' + th.fg + ';overflow:auto;';
    bar.style.background = th.bar;
    bar.style.color = th.fg;
    bar.style.borderBottom = '1px solid ' + th.border;
    w.style.cssText = 'max-width:' + CFG.width + 'px;margin:0 auto;padding:36px 28px 80px;font-size:' + CFG.fontSize + 'px;line-height:1.75;font-family:' + CFG.fontFamily + ';';
    Array.from(w.querySelectorAll('h2,h3,h4,blockquote,pre')).forEach(function (el) { el.style.color = th.fg; });
    sizeLbl.textContent = CFG.fontSize + 'px';
    themeSel.value = CFG.theme;
    widthSel.value = String(CFG.width);
    famSel.value = CFG.fontFamily;
  }
  function btn(label, tip, fn) {
    var b = document.createElement('button');
    b.textContent = label; b.title = tip;
    b.style.cssText = 'padding:4px 10px;border-radius:6px;border:1px solid rgba(128,128,128,0.35);background:transparent;color:inherit;cursor:pointer;font:13px system-ui,sans-serif;';
    b.addEventListener('click', fn);
    return b;
  }
  function sel(items, tip, cur, fn) {
    var s = document.createElement('select');
    s.title = tip;
    s.style.cssText = 'padding:4px 6px;border-radius:6px;border:1px solid rgba(128,128,128,0.35);font:13px system-ui,sans-serif;';
    items.forEach(function (it) { var op = document.createElement('option'); op.value = it[0]; op.textContent = it[1]; s.appendChild(op); });
    s.value = cur;
    s.addEventListener('change', function () { fn(s.value); apply(); save(); });
    return s;
  }
  var sizeLbl = document.createElement('span');
  sizeLbl.style.minWidth = '36px';
  sizeLbl.style.textAlign = 'center';
  bar.appendChild(btn('A−', 'Smaller text', function () { CFG.fontSize = Math.max(13, CFG.fontSize - 1); apply(); save(); }));
  bar.appendChild(sizeLbl);
  bar.appendChild(btn('A+', 'Larger text', function () { CFG.fontSize = Math.min(34, CFG.fontSize + 1); apply(); save(); }));
  var famSel = sel([['Georgia, serif', 'Serif (Georgia)'], ['system-ui, sans-serif', 'Sans-serif'], ['"Palatino Linotype", Palatino, serif', 'Palatino'], ['Consolas, monospace', 'Monospace']], 'Font family', CFG.fontFamily, function (v) { CFG.fontFamily = v; });
  bar.appendChild(famSel);
  var themeSel = sel([['Paper', 'Paper'], ['White', 'White'], ['Sepia', 'Sepia'], ['Dark', 'Dark']], 'Theme', CFG.theme, function (v) { CFG.theme = v; });
  bar.appendChild(themeSel);
  var widthSel = sel([['560', 'Narrow column'], ['680', 'Medium column'], ['820', 'Wide column'], ['1000', 'Extra wide']], 'Column width', String(CFG.width), function (v) { CFG.width = parseInt(v, 10) || 680; });
  bar.appendChild(widthSel);
  var closeB = btn('Close (Esc)', 'Exit reading mode', function () { window.__qbCloseReader && window.__qbCloseReader(); });
  closeB.style.marginLeft = 'auto';
  bar.appendChild(closeB);
  o.appendChild(bar);
  o.appendChild(w);
  window.__qbCloseReader = function () {
    if (window.__qbReaderKey) document.removeEventListener('keydown', window.__qbReaderKey, true);
    o.remove();
    document.documentElement.style.overflow = '';
  };
  window.__qbReaderKey = function (e) {
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); window.__qbCloseReader(); }
  };
  document.addEventListener('keydown', window.__qbReaderKey, true);
  document.body.appendChild(o);
  document.documentElement.style.overflow = 'hidden';
  apply();
  return 'on';
})();
""";

    private string BuildReaderScript() =>
        ReaderScriptTemplate.Replace("__READER_CFG__", JsonSerializer.Serialize(new
        {
            fontSize = Math.Clamp(_settings.ReaderFontSize, 13, 34),
            fontFamily = string.IsNullOrWhiteSpace(_settings.ReaderFontFamily) ? "Georgia, serif" : _settings.ReaderFontFamily,
            theme = _settings.ReaderTheme is "Paper" or "White" or "Sepia" or "Dark" ? _settings.ReaderTheme : "Paper",
            width = Math.Clamp(_settings.ReaderWidth, 480, 1100),
        }));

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
html,body{color-scheme:dark!important;background-color:#18181b!important;color:#e4e4e7!important}
::selection{background:#3b82f6!important;color:#fff!important}
input:not([type=checkbox]):not([type=radio]):not([type=range]):not([type=color]),textarea,select{
  background-color:#232329!important;color:#e4e4e7!important;border-color:#3a3a44!important
}
input[type=range][data-qb-light-range-thumb="1"]::-webkit-slider-thumb{
  background-color:#e4e4e7!important;border-color:#a1a1aa!important
}
""";

    private const string SmartDarkScript = """
(function(enable){
  var KEY='__qbSmartDark';
  function stop(){
    if(window[KEY]){
      try{window[KEY].obs.disconnect();}catch(e){}
      if(window[KEY].timer)clearTimeout(window[KEY].timer);
      delete window[KEY];
    }
    var tagged=document.querySelectorAll('[data-qb-dm]');
    for(var i=0;i<tagged.length;i++){
      var el=tagged[i];
      restoreStyle(el,'background-color','qbOrigBg');
      restoreStyle(el,'color','qbOrigFg');
      restoreStyle(el,'border-color','qbOrigBd');
      restoreStyle(el,'accent-color','qbOrigAccent');
      el.removeAttribute('data-qb-light-range-thumb');
      if(el.dataset.qbOrigBs!==undefined){el.style.boxShadow=el.dataset.qbOrigBs;delete el.dataset.qbOrigBs;}
      restoreStyle(el,'background-image','qbOrigBi');
      delete el.dataset.qbDm;
    }
    document.documentElement.removeAttribute('data-qb-dark');
  }
  if(!enable){stop();return;}
  if(window[KEY]){scan(document.documentElement);return;}
  document.documentElement.setAttribute('data-qb-dark','1');

  function saveStyle(el,prop,key){
    if(el.dataset[key]===undefined){
      el.dataset[key]=el.style.getPropertyValue(prop);
      el.dataset[key+'Pri']=el.style.getPropertyPriority(prop);
    }
  }
  function restoreStyle(el,prop,key){
    if(el.dataset[key]===undefined)return;
    var value=el.dataset[key],priority=el.dataset[key+'Pri']||'';
    if(value)el.style.setProperty(prop,value,priority);
    else el.style.removeProperty(prop);
    delete el.dataset[key];
    delete el.dataset[key+'Pri'];
  }
  var colorCache=Object.create(null),colorContext=null;
  function parseRgba(c){
    if(!c||c==='transparent')return null;
    var m=c.match(/rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([0-9.]+))?\)/);
    if(m){
      var a=m[4]===undefined?1:parseFloat(m[4]);
      return [parseInt(m[1],10),parseInt(m[2],10),parseInt(m[3],10),a];
    }
    var key=c.toLowerCase().trim();
    if(Object.prototype.hasOwnProperty.call(colorCache,key))return colorCache[key];
    try{
      if(window.CSS&&CSS.supports&&!CSS.supports('color',c))return null;
      if(!colorContext){
        var canvas=document.createElement('canvas');
        canvas.width=canvas.height=1;
        colorContext=canvas.getContext('2d',{willReadFrequently:true});
      }
      if(!colorContext)return null;
      colorContext.clearRect(0,0,1,1);
      colorContext.fillStyle=c;
      colorContext.fillRect(0,0,1,1);
      var pixel=colorContext.getImageData(0,0,1,1).data;
      var parsed=[pixel[0],pixel[1],pixel[2],pixel[3]/255];
      if(Object.keys(colorCache).length<512)colorCache[key]=parsed;
      return parsed;
    }catch(e){return null;}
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
    if(el.namespaceURI==='http://www.w3.org/2000/svg')return true;
    if(t==='IMG'||t==='VIDEO'||t==='PICTURE'||t==='CANVAS'||t==='SVG'||t==='PATH'||t==='IFRAME'||t==='AUDIO'||t==='SOURCE')return true;
    if(t==='SCRIPT'||t==='STYLE'||t==='LINK'||t==='META'||t==='TITLE'||t==='HEAD'||t==='TEMPLATE'||t==='NOSCRIPT')return true;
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
  function darkenGradient(value,depth){
    if(!/(?:linear|radial|conic)-gradient\(/i.test(value))return value;
    return value.replace(/rgba?\([^)]*\)|#[0-9a-f]{3,8}\b/gi,function(token){
      var rgb=parseRgba(token);
      if(!rgb&&token.charAt(0)==='#'){
        var hex=token.slice(1);
        if(hex.length===3||hex.length===4)hex=hex.split('').map(function(x){return x+x;}).join('');
        if(hex.length===6||hex.length===8){
          rgb=[parseInt(hex.slice(0,2),16),parseInt(hex.slice(2,4),16),parseInt(hex.slice(4,6),16),hex.length===8?parseInt(hex.slice(6,8),16)/255:1];
        }
      }
      return rgb?darkBg(rgb,depth)||token:token;
    });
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
    if(bgImg&&bgImg!=='none'){
      var nbi=darkenGradient(bgImg,depth);
      if(nbi!==bgImg){
        saveStyle(el,'background-image','qbOrigBi');
        el.style.setProperty('background-image',nbi,'important');
        changed=true;
      }
    }
    var bg=parseRgba(cs.backgroundColor);
    var chrome=isChromeBar(el);
    var skipChromeBg=chrome&&bg&&lum(bg)<0.5;
    if(bg&&bg[3]>0.05&&!skipChromeBg){
      var nbg=darkBg(bg,depth);
      if(nbg){
        saveStyle(el,'background-color','qbOrigBg');
        el.style.setProperty('background-color',nbg,'important');
        changed=true;
      }
    }
    var fg=parseRgba(cs.color);
    if(fg&&fg[3]>0.1){
      var nfg=lightFg(fg);
      if(nfg){
        saveStyle(el,'color','qbOrigFg');
        el.style.setProperty('color',nfg,'important');
        changed=true;
      }
    }
    var accent=parseRgba(cs.accentColor);
    if(accent&&lum(accent)<0.48&&sat(accent)<0.45){
      saveStyle(el,'accent-color','qbOrigAccent');
      el.style.setProperty('accent-color','rgb(190,190,198)','important');
      changed=true;
    }
    if(el.tagName==='INPUT'&&el.type==='range'){
      var thumb=getComputedStyle(el,'::-webkit-slider-thumb');
      var thumbBg=parseRgba(thumb.backgroundColor),thumbBorder=parseRgba(thumb.borderTopColor);
      var darkThumb=(thumbBg&&lum(thumbBg)<0.32&&sat(thumbBg)<0.45)
        ||(thumbBorder&&lum(thumbBorder)<0.32&&sat(thumbBorder)<0.45);
      if(darkThumb){
        el.setAttribute('data-qb-light-range-thumb','1');
        changed=true;
      }
    }
    var bd=parseRgba(cs.borderTopColor);
    if(bd&&bd[3]>0.05&&lum(bd)>0.68&&sat(bd)<0.3){
      saveStyle(el,'border-color','qbOrigBd');
      el.style.setProperty('border-color','rgb(56,56,64)','important');
      changed=true;
    }
    if(changed)el.dataset.qbDm='1';
  }
  function scan(root){
    if(!root||!root.querySelectorAll)return;
    if(root.nodeType===1)process(root,0);
    var list=root.querySelectorAll('*');
    for(var i=0;i<list.length;i++){
      var el=list[i];
      process(el,1);
      if(el.shadowRoot){
        if(window[KEY])window[KEY].obs.observe(el.shadowRoot,{childList:true,subtree:true,attributes:true,attributeFilter:['class']});
        scan(el.shadowRoot);
      }
    }
  }
  var timer=null;
  var pending=[];
  var obs=new MutationObserver(function(muts){
    for(var i=0;i<muts.length;i++){
      if(muts[i].type==='attributes'){
        var changed=muts[i].target;
        if(changed.dataset.qbDm){
          restoreStyle(changed,'background-color','qbOrigBg');
          restoreStyle(changed,'color','qbOrigFg');
          restoreStyle(changed,'border-color','qbOrigBd');
          restoreStyle(changed,'accent-color','qbOrigAccent');
          changed.removeAttribute('data-qb-light-range-thumb');
          restoreStyle(changed,'background-image','qbOrigBi');
          delete changed.dataset.qbDm;
        }
        pending.push(changed);
        continue;
      }
      var added=muts[i].addedNodes;
      for(var j=0;j<added.length;j++){
        if(added[j].nodeType===1)pending.push(added[j]);
      }
    }
    if(!timer&&pending.length)drain();
  });
  var state={obs:obs,timer:null};
  function drain(){
    state.timer=timer=setTimeout(function(){
        timer=null;
        state.timer=null;
        var batch=pending.splice(0,40);
        for(var k=0;k<batch.length;k++)scan(batch[k]);
        if(pending.length)drain();
      },50);
  }
  obs.observe(document.documentElement,{childList:true,subtree:true,attributes:true,attributeFilter:['class']});
  window[KEY]=state;
  if(document.documentElement)process(document.documentElement,0);
  if(document.body)scan(document.body);
})
""";
}

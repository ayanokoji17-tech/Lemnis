using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// History as a real tab (lemnis://history). The page is generated in-process; nothing is written to disk or sent anywhere.
public partial class MainWindow
{
    private const string HistoryUrl = "lemnis://history/";

    private static bool IsHistoryUrl(string? url) => url != null && url.StartsWith("lemnis://history", StringComparison.OrdinalIgnoreCase);

    private static List<CoreWebView2CustomSchemeRegistration> LemnisSchemes() =>
        new() { new CoreWebView2CustomSchemeRegistration("lemnis") { TreatAsSecure = true, HasAuthorityComponent = true } };

    private void OpenHistoryTab()
    {
        CloseOverlays();
        var open = _current?.Tabs.FirstOrDefault(t => IsHistoryUrl(t.Url));
        if (open != null) _ = ActivateTabAsync(open);
        else _ = AddTabAsync(HistoryUrl, _current?.Name, true);
    }

    private void WireHistoryPage(CoreWebView2 core)
    {
        try
        {
            core.AddWebResourceRequestedFilter("lemnis://history*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) =>
            {
                if (!IsHistoryUrl(e.Request.Uri)) return;
                var body = new MemoryStream(Encoding.UTF8.GetBytes(BuildHistoryHtml()));
                e.Response = core.Environment.CreateWebResourceResponse(body, 200, "OK", "Content-Type: text/html; charset=utf-8");
            };
        }
        catch { }   // plain-engine fallback without the scheme: the rest of the browser still works
    }

    private static string HistoryKey(HistoryEntry h) => h.VisitedAt.Ticks + "|" + h.Url;

    /// <summary>Messages from the history page. The caller has already checked that the sender is that page.</summary>
    private void OnHistoryMessage(BrowserTab tab, string type, JsonElement root)
    {
        var core = tab.View.CoreWebView2;
        if (core == null) return;
        switch (type)
        {
            case "history.open":
                string url = Prop(root, "url");
                if (url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) _ = AddTabAsync(url, tab.SpaceName, false);
                return;
            case "history.delete":
                if (!root.TryGetProperty("keys", out var arr) || arr.ValueKind != JsonValueKind.Array) return;
                var keys = arr.EnumerateArray().Select(x => x.GetString() ?? "").ToHashSet();
                foreach (var h in _settings.History.Where(h => keys.Contains(HistoryKey(h))))
                    _settings.HistoryDeleted.Add(SyncHistoryKey(h));
                if (_settings.HistoryDeleted.Count > 5000) _settings.HistoryDeleted.RemoveRange(0, _settings.HistoryDeleted.Count - 5000);
                _settings.History.RemoveAll(h => keys.Contains(HistoryKey(h)));
                break;
            case "history.clear":
                _settings.History.Clear();
                _settings.HistoryDeleted.Clear();
                _settings.HistoryClearedAt = DateTime.Now;   // stops folder sync bringing old entries back
                _settings.ClosedTabStack.Clear();
                _settings.ClosedTabTitles.Clear();
                try { _ = core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.BrowsingHistory); } catch { }
                break;
            case "history.list": break;
            default: return;
        }
        if (type != "history.list") { QueueSave(); RefreshHistoryAndDownloadsUi(); }
        var items = Enumerable.Reverse(_settings.History)
            .Select(h => new { k = HistoryKey(h), t = h.Title, u = h.Url, at = new DateTimeOffset(h.VisitedAt).ToUnixTimeMilliseconds() });
        core.PostWebMessageAsJson(JsonSerializer.Serialize(new { type = "history", items }));
    }

    private static string SyncHistoryKey(HistoryEntry h) => SyncKeyUrl(h.Url) + "|" + h.VisitedAt.ToString("yyyyMMddHHmm");

    private string BuildHistoryHtml()
    {
        string Css(string key, string fallback) =>
            Application.Current.TryFindResource(key) is SolidColorBrush b ? $"#{b.Color.R:x2}{b.Color.G:x2}{b.Color.B:x2}" : fallback;
        var surface = (Application.Current.TryFindResource("SurfaceBrush") as SolidColorBrush)?.Color ?? Colors.White;
        bool dark = surface.R + surface.G + surface.B < 384;
        return HistoryHtml
            .Replace("__BG__", Css("SurfaceBrush", "#ffffff"))
            .Replace("__FG__", Css("TextBrush", "#171717"))
            .Replace("__SUB__", Css("SubtleBrush", "#777777"))
            .Replace("__SCHEME__", dark ? "dark" : "light");
    }

    private const string HistoryHtml = """
<!doctype html><html><head><meta charset="utf-8"><title>History</title>
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'">
<style>
:root{color-scheme:__SCHEME__;--bg:__BG__;--fg:__FG__;--sub:__SUB__;--line:color-mix(in srgb,var(--fg) 11%,transparent);--soft:color-mix(in srgb,var(--fg) 5%,transparent)}
body{margin:0;background:var(--bg);color:var(--fg);font:14px/1.4 "Segoe UI Variable Text","Segoe UI",sans-serif}
main{max-width:960px;margin:0 auto;padding:0 24px 80px}
body.mind main{max-width:none;padding:0 24px 16px;height:100vh;box-sizing:border-box;display:flex;flex-direction:column}
header{position:sticky;top:0;background:var(--bg);padding:28px 0 12px;border-bottom:1px solid var(--line);z-index:2}
.top{display:flex;align-items:center;justify-content:space-between;gap:12px;flex-wrap:wrap;margin-bottom:14px}
h1{font:600 32px "Segoe UI Variable Display","Segoe UI",sans-serif;margin:0}
.seg{display:inline-flex;padding:3px;border:1px solid var(--line);border-radius:12px;background:var(--soft);gap:2px}
.seg button{border:none;border-radius:9px;padding:6px 14px;font-size:13px;font-weight:500}
.seg button.active{background:var(--fg);color:var(--bg)}
.bar{display:flex;gap:8px;flex-wrap:wrap;align-items:center}
input[type=search]{flex:1;min-width:200px;padding:9px 14px;border:1px solid var(--line);border-radius:10px;background:var(--soft);color:inherit;font:inherit}
button{padding:8px 14px;border:1px solid var(--line);border-radius:10px;background:none;color:inherit;font:inherit;cursor:pointer}
button:hover:enabled{background:var(--soft)}button:disabled{opacity:.4;cursor:default}
button.danger{color:#d9363e}button.armed{background:#d9363e;border-color:#d9363e;color:#fff}button.armed:hover:enabled{background:#b92b32}
h2{font-size:14px;font-weight:600;margin:28px 0 6px}
label,.row{display:flex;align-items:center;gap:12px}
.row{padding:7px 8px;border-radius:8px;content-visibility:auto;contain-intrinsic-size:36px}
.row:hover{background:var(--soft)}.row.on{background:color-mix(in srgb,var(--fg) 10%,transparent)}
input[type=checkbox]{accent-color:var(--fg);width:15px;height:15px;margin:0;flex:none}
time,.host{color:var(--sub);font-size:12px;flex:none}time{width:64px}
a{color:inherit;text-decoration:none;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;min-width:0}a:hover{text-decoration:underline}
.host{max-width:30%;overflow:hidden;text-overflow:ellipsis;white-space:nowrap}
p{color:var(--sub);margin-top:32px}
#mindWrap{display:none;position:relative;flex:1;min-height:460px;margin-top:12px;border:1px solid var(--line);border-radius:14px;background:radial-gradient(circle at 50% 50%,color-mix(in srgb,var(--fg) 4%,transparent),transparent 70%);overflow:hidden;cursor:grab;user-select:none}
#mindWrap.drag{cursor:grabbing}
body.mind #list{display:none}
body.mind #mindWrap{display:block}
body.mind .classicOnly{display:none}
#mindStage{position:absolute;left:0;top:0;transform-origin:0 0}
#mindSvg{position:absolute;left:0;top:0;overflow:visible;pointer-events:none}
.node{position:absolute;transform:translate(-50%,-50%);border:1px solid var(--line);background:var(--bg);border-radius:12px;padding:7px 12px;box-shadow:0 4px 14px color-mix(in srgb,var(--fg) 7%,transparent);white-space:nowrap;cursor:pointer;transition:transform .12s,border-color .12s}
.node:hover{border-color:var(--fg);transform:translate(-50%,-50%) scale(1.04);z-index:3}
.node.root{padding:11px 18px;border-radius:16px;font-weight:600;font-size:15px;border-width:1.5px;background:var(--fg);color:var(--bg)}
.node.dom{display:flex;align-items:center;gap:8px;font-weight:600;font-size:13px}
.node.dom .dot{width:9px;height:9px;border-radius:50%;flex:none}
.node.dom .cnt{font-size:11px;color:var(--sub);font-weight:500;padding:1px 6px;border-radius:8px;background:var(--soft)}
.node.leaf{max-width:230px;padding:6px 10px;border-radius:10px;font-size:12.5px;display:flex;align-items:center;gap:7px}
.node.leaf .ttl{overflow:hidden;text-overflow:ellipsis;white-space:nowrap;min-width:0}
.node.leaf .tm{font-size:11px;color:var(--sub);flex:none}
.mindTools{position:absolute;right:12px;bottom:12px;display:flex;gap:6px;z-index:4;background:var(--bg);padding:4px;border:1px solid var(--line);border-radius:11px}
.mindTools button{padding:5px 10px;font-size:12px;border-radius:8px}
.mindHint{position:absolute;left:14px;bottom:14px;font-size:12px;color:var(--sub);pointer-events:none}
</style></head><body><main>
<header>
<div class="top"><h1>History</h1>
<div class="seg" role="tablist" aria-label="History view">
<button id="viewClassic" class="active" type="button">Classic</button>
<button id="viewMind" type="button">Mindmap</button>
</div></div>
<div class="bar">
<input type="search" id="q" placeholder="Search history" autofocus>
<button id="all" class="classicOnly">Select all shown</button><button id="del" class="danger classicOnly" disabled>Delete selected</button><button id="clear" class="danger">Delete all history</button>
</div></header><div id="list"></div>
<div id="mindWrap"><div id="mindStage"><svg id="mindSvg"></svg><div id="mindNodes"></div></div>
<div class="mindHint">Drag to pan · Scroll to zoom · Click a domain to expand/collapse · Click a page to open</div>
<div class="mindTools"><button id="mExpand" type="button">Expand all</button><button id="mCollapse" type="button">Collapse all</button><button id="mZoomOut" type="button">-</button><button id="mReset" type="button">Fit</button><button id="mZoomIn" type="button">+</button></div>
</div></main>
<script>
const $=id=>document.getElementById(id),post=m=>chrome.webview.postMessage(JSON.stringify(m));
let items=[],shown=[],sel=new Set(),last=-1,armed=null,mode='classic',expanded=new Set(),autoExp=true;
let panX=0,panY=0,zoom=1,drag=null;
try{if(localStorage.getItem('lemnis.histView')==='mind')mode='mind'}catch{}
function el(tag,props,...kids){const e=Object.assign(document.createElement(tag),props);e.append(...kids);return e}
function host(u){try{return new URL(u).host.replace(/^www\./,'')||'local'}catch{return 'other'}}
function hostHue(h){let s=0;for(let i=0;i<h.length;i++)s=(s*31+h.charCodeAt(i))%360;return s}
function disarm(){if(!armed)return;armed.classList.remove('armed');armed=null;$('clear').textContent='Delete all history';sync()}
// two clicks to delete: the first one arms the button
function confirmThen(btn,label,act){if(armed!==btn){disarm();armed=btn;btn.classList.add('armed');btn.textContent=label;return}disarm();act()}
function sync(){
 document.querySelectorAll('.row').forEach(r=>{const on=sel.has(r.dataset.k);r.classList.toggle('on',on);r.firstChild.checked=on});
 document.querySelectorAll('h2 input').forEach(c=>{const n=c.keys.filter(k=>sel.has(k)).length;c.checked=n===c.keys.length;c.indeterminate=n>0&&n<c.keys.length});
 $('del').disabled=!sel.size;if(armed!==$('del'))$('del').textContent=sel.size?'Delete selected ('+sel.size+')':'Delete selected';
}
function applyMode(){
 document.body.classList.toggle('mind',mode==='mind');
 $('viewClassic').classList.toggle('active',mode==='classic');
 $('viewMind').classList.toggle('active',mode==='mind');
 try{localStorage.setItem('lemnis.histView',mode)}catch{}
 if(mode==='mind'){renderMind();if(!drag)fitMind()}
}
function applyTransform(){$('mindStage').style.transform='translate('+panX+'px,'+panY+'px) scale('+zoom+')'}
function fitMind(){
 const w=$('mindWrap').clientWidth||800,h=$('mindWrap').clientHeight||500;
 zoom=1;panX=w/2;panY=h/2;applyTransform();
}
function renderMind(){
 const nodesEl=$('mindNodes'),svg=$('mindSvg');
 nodesEl.replaceChildren();svg.replaceChildren();
 const groups=new Map();
 shown.slice(0,220).forEach(i=>{
  const h=host(i.u);
  if(!groups.has(h))groups.set(h,[]);
  groups.get(h).push(i);
 });
 const doms=[...groups.entries()];
 if(autoExp&&doms.length){expanded=new Set(doms.slice(0,4).map(d=>d[0]));autoExp=false}
 const hasQ=$('q').value.trim().length>0;
 const root=el('div',{className:'node root',textContent:shown.length?'History ('+shown.length+')':'No history'});
 root.style.left='0px';root.style.top='0px';
 nodesEl.append(root);
 if(!doms.length)return;
 const n=doms.length,ringR=Math.max(175,Math.min(340,120+n*14));
 doms.forEach(([dom,list],idx)=>{
  const ang=(idx/n)*Math.PI*2-Math.PI/2;
  const dx=Math.cos(ang)*ringR,dy=Math.sin(ang)*ringR;
  const hue=hostHue(dom),col='hsl('+hue+' 72% 52%)';
  const isExp=hasQ||expanded.has(dom);
  svg.append(makeCurve(0,0,dx,dy,col,0.45,2));
  const dn=el('div',{className:'node dom',title:dom+' ('+list.length+' visits)'},
   el('span',{className:'dot',style:'background:'+col}),
   el('span',{textContent:dom}),
   el('span',{className:'cnt',textContent:String(list.length)})
  );
  dn.style.left=dx+'px';dn.style.top=dy+'px';
  dn.onclick=e=>{e.stopPropagation();if(expanded.has(dom))expanded.delete(dom);else expanded.add(dom);renderMind()};
  nodesEl.append(dn);
  if(!isExp)return;
  const leaves=list.slice(0,8);
  const spread=Math.min(1.25,Math.max(0.45,leaves.length*0.18));
  const leafR=ringR+165+Math.max(0,leaves.length-3)*12;
  leaves.forEach((item,li)=>{
   const off=leaves.length===1?0:((li/(leaves.length-1))-0.5)*spread;
   const la=ang+off;
   const lx=Math.cos(la)*leafR,ly=Math.sin(la)*leafR;
   svg.append(makeCurve(dx,dy,lx,ly,col,0.3,1.4));
   const d=new Date(item.at);
   const ln=el('div',{className:'node leaf',title:(item.t||item.u)+'\n'+item.u},
    el('span',{className:'ttl',textContent:item.t||dom}),
    el('span',{className:'tm',textContent:d.toLocaleTimeString(undefined,{hour:'numeric',minute:'2-digit'})})
   );
   ln.style.left=lx+'px';ln.style.top=ly+'px';
   ln.onclick=e=>{e.stopPropagation();if(e.ctrlKey)post({type:'history.open',url:item.u});else location.href=item.u};
   nodesEl.append(ln);
  });
 });
}
function makeCurve(x1,y1,x2,y2,col,op,sw){
 const p=document.createElementNS('http://www.w3.org/2000/svg','path');
 const mx=(x1+x2)/2,my=(y1+y2)/2;
 p.setAttribute('d','M'+x1+','+y1+' Q'+mx+','+y1+' '+x2+','+y2);
 p.setAttribute('fill','none');p.setAttribute('stroke',col);p.setAttribute('stroke-opacity',op);p.setAttribute('stroke-width',sw);
 return p;
}
function render(){
 const q=$('q').value.toLowerCase().split(/\s+/).filter(Boolean);
 shown=items.filter(i=>q.every(w=>(i.t+' '+i.u).toLowerCase().includes(w)));
 const out=document.createDocumentFragment();let day='',dayBox;
 shown.forEach((i,n)=>{
  const d=new Date(i.at),name=d.toLocaleDateString(undefined,{weekday:'long',day:'numeric',month:'long',year:'numeric'});
  if(name!==day){day=name;const box=el('input',{type:'checkbox'});box.keys=[];dayBox=box;
   box.onchange=()=>{disarm();box.keys.forEach(k=>box.checked?sel.add(k):sel.delete(k));sync()};
   out.append(el('h2',{},el('label',{style:'padding:0 8px'},box,name)))}
  dayBox.keys.push(i.k);
  const cb=el('input',{type:'checkbox',ariaLabel:'Select '+i.t});
  cb.onclick=e=>{disarm();const on=cb.checked,from=e.shiftKey&&last>=0?last:n;
   for(let x=Math.min(from,n);x<=Math.max(from,n);x++)on?sel.add(shown[x].k):sel.delete(shown[x].k);last=n;sync()};
  const a=el('a',{href:i.u,textContent:i.t||i.u,title:i.u});
  a.onclick=e=>{if(e.ctrlKey){e.preventDefault();post({type:'history.open',url:i.u})}};
  const row=el('div',{className:'row'},cb,el('time',{textContent:d.toLocaleTimeString(undefined,{hour:'numeric',minute:'2-digit'})}),a,el('span',{className:'host',textContent:host(i.u)}));
  row.dataset.k=i.k;out.append(row);
 });
 if(!shown.length)out.append(el('p',{textContent:items.length?'No pages match your search.':'Pages you visit will appear here.'}));
 $('list').replaceChildren(out);last=-1;sync();
 if(mode==='mind')renderMind();
}
$('viewClassic').onclick=()=>{mode='classic';applyMode()};
$('viewMind').onclick=()=>{mode='mind';applyMode()};
$('mExpand').onclick=()=>{shown.slice(0,220).forEach(i=>expanded.add(host(i.u)));renderMind()};
$('mCollapse').onclick=()=>{expanded.clear();renderMind()};
$('mReset').onclick=()=>fitMind();
$('mZoomIn').onclick=()=>{zoom=Math.min(2.4,zoom*1.2);applyTransform()};
$('mZoomOut').onclick=()=>{zoom=Math.max(0.35,zoom/1.2);applyTransform()};
$('mindWrap').onmousedown=e=>{if(e.target.closest('.node,.mindTools'))return;drag={x:e.clientX-panX,y:e.clientY-panY};$('mindWrap').classList.add('drag')};
addEventListener('mousemove',e=>{if(!drag)return;panX=e.clientX-drag.x;panY=e.clientY-drag.y;applyTransform()});
addEventListener('mouseup',()=>{drag=null;$('mindWrap').classList.remove('drag')});
$('mindWrap').addEventListener('wheel',e=>{
 e.preventDefault();
 const r=$('mindWrap').getBoundingClientRect();
 const mx=e.clientX-r.left,my=e.clientY-r.top;
 const nz=Math.max(0.35,Math.min(2.4,zoom*(e.deltaY<0?1.12:0.89)));
 panX=mx-(mx-panX)*(nz/zoom);panY=my-(my-panY)*(nz/zoom);zoom=nz;applyTransform();
},{passive:false});
// a search change drops the selection, so nothing hidden can be deleted by accident
$('q').oninput=()=>{disarm();sel.clear();render()};
$('all').onclick=()=>{disarm();shown.forEach(i=>sel.add(i.k));sync()};
$('del').onclick=()=>confirmThen($('del'),'Click again to delete '+sel.size,()=>{post({type:'history.delete',keys:[...sel]});sel.clear()});
$('clear').onclick=()=>confirmThen($('clear'),'Click again to delete everything',()=>{sel.clear();post({type:'history.clear'})});
addEventListener('keydown',e=>{if(e.key==='Escape'){disarm();sel.clear();sync()}else if(e.key==='Delete'&&sel.size&&e.target.type!=='search')$('del').click()});
chrome.webview.addEventListener('message',e=>{if(e.data&&e.data.type==='history'){items=e.data.items;render()}});
document.addEventListener('visibilitychange',()=>{if(!document.hidden)post({type:'history.list'})});
applyMode();
post({type:'history.list'});
</script></body></html>
""";
}

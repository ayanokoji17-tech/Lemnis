using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;

namespace Lemnis;

// Font settings (0.14.56): a default page font and a minimum font size (Settings > Appearance > Page fonts).
// WebView2 SDK 1.0.2957.106 has no font preferences API, so this is done by a script injected into pages opened after the
// setting changed (restart or reload to be sure):
//  * Page font (blank = each site's own fonts): a <style> sets font-family !important on text elements. Elements whose
//    class names look like icon fonts (icon, fa-, material, glyph, symbol) and code/pre/kbd/samp are left alone, but a
//    site with an unusual icon font can still show wrong symbols: clear the setting if so.
//  * Minimum font size: after the page loads, text elements under the size get it (one pass over at most 4000 elements,
//    done when the browser is idle). Both are OFF by default, so there is no cost unless you turn them on.
public partial class MainWindow
{
    private static readonly string[] MinFontChoices = { "Off", "10 px", "12 px", "14 px", "16 px", "18 px" };

    private string? BuildFontScript()
    {
        string font = Regex.Replace(_settings.PageFont ?? "", @"[^\p{L}\p{N} \-]", "").Trim();
        int min = _settings.MinFontSize;
        if (font.Length == 0 && min <= 0) return null;
        string fam = font.Length == 0 ? "" : "'" + font + "', sans-serif";
        return "(function(){try{" +
            (fam.Length == 0 ? "" :
                "var st=document.createElement('style');st.textContent=\"" +
                ":where(body,p,li,td,th,h1,h2,h3,h4,h5,h6,a,div,label,button,input,textarea,select,article,section,blockquote,figcaption,span):not([class*=icon i]):not([class*=fa-]):not([class*=material i]):not([class*=glyph i]):not([class*=symbol i]):not(.fa):not(.fas):not(.far):not(.fab)" +
                "{font-family:" + fam + " !important}\";" +
                "(document.head||document.documentElement).appendChild(st);") +
            (min <= 0 ? "" :
                "var MIN=" + min + ";function fix(){var w=document.createTreeWalker(document.body||document.documentElement,NodeFilter.SHOW_TEXT),n,c=0,seen=new Set();" +
                "while((n=w.nextNode())&&c<4000){var p=n.parentElement;if(!p||seen.has(p)||!n.nodeValue.trim())continue;seen.add(p);c++;" +
                "var s=parseFloat(getComputedStyle(p).fontSize);if(s&&s<MIN)p.style.setProperty('font-size',MIN+'px','important');}}" +
                "function run(){(window.requestIdleCallback||function(f){setTimeout(f,300)})(fix)}" +
                "if(document.readyState==='complete')run();else window.addEventListener('load',run);") +
            "}catch(e){}})();";
    }

    private void WireFonts(CoreWebView2 core)
    {
        if (RunFlags.Bench) return;
        var script = BuildFontScript();
        if (script is null) return;
        try { _ = core.AddScriptToExecuteOnDocumentCreatedAsync(script); } catch { }
    }

    private void AddFontSettingsRows()
    {
        AddRow("Appearance", "pagefonts", "Page fonts", "\uE8D2", "\uE8D2",
            "Page font", "Replace the font on web pages (type a font name such as Segoe UI or Georgia). Empty keeps each site's own. Applies to pages opened afterwards",
            SettingText(() => _settings.PageFont, v => _settings.PageFont = v, 200),
            extraWords: "font typeface default font family text web pages");
        string cur = _settings.MinFontSize <= 0 ? "Off" : _settings.MinFontSize + " px";
        AddRow("Appearance", "pagefonts", "Page fonts", "\uE8D2", "\uE8D2",
            "Minimum font size", "Make tiny text on web pages at least this big. Applies to pages opened afterwards",
            SettingCombo(MinFontChoices, () => _settings.MinFontSize == 0 ? "Off" : _settings.MinFontSize + " px",
                v => _settings.MinFontSize = v == "Off" ? 0 : int.Parse(v.Split(' ')[0])),
            extraWords: "minimum font size small text tiny readable accessibility zoom");
    }

}

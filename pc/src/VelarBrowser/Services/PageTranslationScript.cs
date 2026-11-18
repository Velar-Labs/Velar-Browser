using System.Text.Json;

namespace VelarBrowser.Services;

// Script injected into every document. It walks the visible text once, keeps the original
// strings in memory and swaps them in place, so the page never navigates and keeps its layout.
// Dynamic pages report new text through a token that the page itself cannot read.
public static class PageTranslationScript
{
    public static string Build(string token) =>
        "(function(){if(window.__velarPageTranslate)return;var token=" + JsonSerializer.Serialize(token) + ";" +
        "var seen=new WeakMap(),nodes=[],originals=[],leads=[],trails=[],pending={},nextId=1;" +
        "var observer=null,active=false,timer=0;" +
        "function allowed(el){if(!el)return false;var tag=(el.nodeName||'').toUpperCase();" +
        "if(tag=='SCRIPT'||tag=='STYLE'||tag=='NOSCRIPT'||tag=='TEXTAREA'||tag=='INPUT'||tag=='CODE'||" +
        "tag=='PRE'||tag=='KBD'||tag=='SAMP'||tag=='VAR'||tag=='SVG'||tag=='CANVAS'||tag=='SELECT')return false;" +
        "if(el.isContentEditable)return false;" +
        "try{if(el.closest('[translate=no],.notranslate,[contenteditable=\"true\"]'))return false;}catch(e){}" +
        "return true;}" +
        "function collect(root){var out=[];var body=root||document.body;if(!body)return out;" +
        "var walker=document.createTreeWalker(body,NodeFilter.SHOW_TEXT,null),n;" +
        "while((n=walker.nextNode())){if(seen.has(n))continue;var value=n.nodeValue||'';var text=value.trim();" +
        "if(text.length<2||text.length>3000)continue;" +
        "if(!/[A-Za-z\\u00C0-\\u024F\\u0370-\\u03FF\\u0400-\\u04FF\\u0590-\\u05FF\\u0600-\\u06FF" +
        "\\u0900-\\u097F\\u3040-\\u30FF\\u4E00-\\u9FFF\\uAC00-\\uD7AF]/.test(text))continue;" +
        "if(!allowed(n.parentElement))continue;seen.set(n,true);nodes.push(n);originals.push(value);" +
        "var a=value.match(/^(\\s*)/);leads.push(a?a[1]:'');var b=value.match(/(\\s*)$/);trails.push(b?b[1]:'');" +
        "out.push(text);}return out;}" +
        "function apply(start,list){for(var i=0;i<list.length;i++){var node=nodes[start+i],text=list[i];" +
        "if(!node||typeof text!=='string'||!text)continue;" +
        "try{node.nodeValue=leads[start+i]+text+trails[start+i];}catch(e){}}}" +
        "function watch(){if(observer||!document.body)return;observer=new MutationObserver(function(){" +
        "if(!active)return;clearTimeout(timer);timer=setTimeout(function(){if(!active)return;" +
        "var list=collect(document.body);if(!list.length)return;var id=nextId++;" +
        "pending[id]=nodes.length-list.length;" +
        "try{chrome.webview.postMessage({type:'velar-translate-more',token:token,id:id,texts:list});}catch(e){}" +
        "},700);});observer.observe(document.body,{childList:true,subtree:true});}" +
        "window.__velarPageTranslate={" +
        "begin:function(){if(active)window.__velarPageTranslate.restore();active=true;" +
        "var list=collect(document.body);watch();return {start:0,texts:list};}," +
        "apply:function(start,list){apply(start,list);}," +
        "applyMore:function(id,list){var start=pending[id];if(start===undefined)return;delete pending[id];" +
        "apply(start,list);}," +
        "restore:function(){active=false;if(observer){observer.disconnect();observer=null;}clearTimeout(timer);" +
        "for(var i=0;i<nodes.length;i++){try{if(nodes[i])nodes[i].nodeValue=originals[i];}catch(e){}}" +
        "seen=new WeakMap();nodes=[];originals=[];leads=[];trails=[];pending={};return true;}" +
        "};})();";

    public static string Begin() => "window.__velarPageTranslate?window.__velarPageTranslate.begin():null;";

    public static string Apply(int start, string[] translations) =>
        "window.__velarPageTranslate&&window.__velarPageTranslate.apply(" + start + "," +
        JsonSerializer.Serialize(translations) + ");";

    public static string ApplyMore(int id, string[] translations) =>
        "window.__velarPageTranslate&&window.__velarPageTranslate.applyMore(" + id + "," +
        JsonSerializer.Serialize(translations) + ");";

    public static string Restore() => "window.__velarPageTranslate&&window.__velarPageTranslate.restore();";
}

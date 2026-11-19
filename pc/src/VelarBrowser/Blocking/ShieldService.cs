using System.IO;
using Microsoft.Web.WebView2.Core;
using VelarBrowser.Core;
using VelarBrowser.Storage;

namespace VelarBrowser.Blocking;

public sealed class ShieldService
{
    private readonly RuleStore _rules;
    private readonly ProfileStore _profile;
    private readonly Action<BrowserTab> _onBlocked;

    public ShieldService(RuleStore rules, ProfileStore profile, Action<BrowserTab> onBlocked)
    {
        _rules = rules;
        _profile = profile;
        _onBlocked = onBlocked;
    }

    public void Attach(BrowserTab tab, CoreWebView2 core)
    {
        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
        core.WebResourceRequested += (_, args) => OnRequest(tab, core, args);
    }

    private void OnRequest(BrowserTab tab, CoreWebView2 core, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var url = args.Request.Uri;
        if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var requestUri)) return;
        var topHost = UrlResolver.HostKey(core.Source ?? tab.Url);
        if (!_profile.IsShieldEnabled(topHost)) return;
        // Never answer a document request with a synthetic response: WebView2 aborts the
        // navigation (ERR_ABORTED) and the retry logic reloads the page forever. Subresources
        // are what ad lists target anyway.
        if (args.ResourceContext == CoreWebView2WebResourceContext.Document) return;
        var resourceType = MapContext(args.ResourceContext);
        var thirdParty = UrlResolver.IsThirdParty(requestUri.Host, topHost);
        if (!_rules.IsBlocked(url, topHost, resourceType, thirdParty)) return;

        args.Response = core.Environment.CreateWebResourceResponse(
            new MemoryStream(), 403, "Blocked by Velar Shields", "Content-Type: text/plain");
        tab.BlockedCount++;
        _profile.IncrementBlocked(topHost);
        _onBlocked(tab);
    }

    private static string MapContext(CoreWebView2WebResourceContext context) => context switch
    {
        CoreWebView2WebResourceContext.Document => "document",
        CoreWebView2WebResourceContext.Stylesheet => "stylesheet",
        CoreWebView2WebResourceContext.Image => "image",
        CoreWebView2WebResourceContext.Media => "media",
        CoreWebView2WebResourceContext.Font => "font",
        CoreWebView2WebResourceContext.Script => "script",
        CoreWebView2WebResourceContext.XmlHttpRequest => "xmlhttprequest",
        CoreWebView2WebResourceContext.Fetch => "xmlhttprequest",
        CoreWebView2WebResourceContext.Ping => "ping",
        _ => "other"
    };
}

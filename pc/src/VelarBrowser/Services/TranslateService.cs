namespace VelarBrowser.Services;

// Same mechanism Brave uses: the page is opened through the translate.goog proxy, which keeps
// links rewritten and never redirects the user away from the translated copy.
public static class TranslateService
{
    public static string? ToPortuguese(string url) => ToLanguage(url, "pt");

    public static string? ToLanguage(string url, string target)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return null;
        if (uri.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase)) return null;
        if (uri.Host.Length == 0) return null;
        // Local and internal hosts are not reachable through the public proxy.
        if (!uri.Host.Contains('.') ||
            uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) return null;
        var builder = new UriBuilder(uri)
        {
            Scheme = Uri.UriSchemeHttps,
            Host = uri.Host.Replace('.', '-') + ".translate.goog",
            Port = -1
        };
        var query = string.IsNullOrEmpty(uri.Query) ? "?" : uri.Query.TrimEnd('?') + "&";
        builder.Query = query.TrimStart('?') + "_x_tr_sl=auto&_x_tr_tl=" + target + "&_x_tr_hl=pt-BR";
        return builder.Uri.AbsoluteUri;
    }
}

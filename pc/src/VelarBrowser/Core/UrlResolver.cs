using System.Text.RegularExpressions;

namespace VelarBrowser.Core;

public static class UrlResolver
{
    public const string GoogleSearch = "https://www.google.com/search?q={0}";
    private static readonly Regex DomainLike = new(@"^[^\s/]+\.[^\s/]{2,}(:\d+)?(/.*)?$", RegexOptions.Compiled);
    private static readonly HashSet<string> TwoLevelSuffixes = new(StringComparer.OrdinalIgnoreCase)
    {
        "com.br", "co.uk", "com.au", "co.jp", "com.mx", "com.ar", "com.co",
        "co.in", "com.tr", "com.cn", "com.tw", "co.kr", "com.sg", "com.hk"
    };

    public static string SearchTemplate(string engine) => engine switch
    {
        "DuckDuckGo" => "https://duckduckgo.com/?q={0}",
        "Bing" => "https://www.bing.com/search?q={0}",
        _ => GoogleSearch
    };

    public static Uri Resolve(string input) => Resolve(input, GoogleSearch);

    public static Uri Resolve(string input, string searchTemplate)
    {
        input = (input ?? "").Trim();
        if (input.Length == 0) throw new ArgumentException("empty input", nameof(input));
        if (Uri.TryCreate(input, UriKind.Absolute, out var abs) &&
            (abs.Scheme == Uri.UriSchemeHttp || abs.Scheme == Uri.UriSchemeHttps || abs.Scheme == "file"))
        {
            return abs;
        }
        if (DomainLike.IsMatch(input)) return new Uri("https://" + input);
        return new Uri(string.Format(searchTemplate, Uri.EscapeDataString(input)));
    }

    // Local dev servers rarely have TLS; Brave's HTTPS-by-Default also exempts loopback.
    public static Uri UpgradeToHttps(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback
            ? new UriBuilder(uri) { Scheme = Uri.UriSchemeHttps, Port = -1 }.Uri
            : uri;

    public static string HostKey(Uri uri) =>
        uri.Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? uri.Host[4..] : uri.Host;

    public static string HostKey(string? url)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? HostKey(uri) : "";
    }

    public static string BaseDomain(string host)
    {
        host = host.Trim('.').ToLowerInvariant();
        if (System.Net.IPAddress.TryParse(host, out _)) return host;
        var labels = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (labels.Length <= 2) return host;
        var lastTwo = labels[^2] + "." + labels[^1];
        return TwoLevelSuffixes.Contains(lastTwo) ? labels[^3] + "." + lastTwo : lastTwo;
    }

    public static bool IsThirdParty(string requestHost, string topHost)
    {
        if (string.IsNullOrEmpty(requestHost) || string.IsNullOrEmpty(topHost)) return false;
        return !string.Equals(BaseDomain(requestHost), BaseDomain(topHost), StringComparison.OrdinalIgnoreCase);
    }

    public static string NormalizeUserInput(string input) => (input ?? "").Trim();
}

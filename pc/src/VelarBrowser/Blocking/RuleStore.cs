using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace VelarBrowser.Blocking;

public sealed class RuleStore
{
    private sealed class RulePattern
    {
        private Regex? _regex;
        private bool _failed;

        public char Kind { get; init; }
        public string Literal { get; init; } = "";
        public string RegexSource { get; init; } = "";
        public bool? ThirdParty { get; init; }
        public string[] Types { get; init; } = Array.Empty<string>();
        public string[] Domains { get; init; } = Array.Empty<string>();
        public string[] ExcludeDomains { get; init; } = Array.Empty<string>();

        public Regex? GetRegex()
        {
            if (_regex != null || _failed) return _regex;
            try
            {
                _regex = new Regex(RegexSource, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    TimeSpan.FromMilliseconds(50));
            }
            catch
            {
                _failed = true;
            }
            return _regex;
        }
    }

    private readonly HashSet<string> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _exceptions = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<RulePattern> _blockPatterns = new();
    private readonly List<RulePattern> _exceptionPatterns = new();
    private readonly Dictionary<string, string[]> _cosmetic = new(StringComparer.OrdinalIgnoreCase);

    public string Version { get; private set; } = "indisponível";
    public string? LoadError { get; private set; }
    public bool IsLoaded { get; private set; }
    public string GenericCss { get; private set; } = "";
    public int HostCount => _hosts.Count;
    public int PatternCount => _blockPatterns.Count;

    public static RuleStore Load(string directory)
    {
        var store = new RuleStore();
        try
        {
            if (!Directory.Exists(directory))
            {
                store.LoadError = $"Pasta de filtros não encontrada: {directory}";
                return store;
            }
            var hostsPath = Path.Combine(directory, "hosts.txt");
            if (!File.Exists(hostsPath))
            {
                store.LoadError = "Pacote de filtros incompleto (hosts.txt ausente).";
                return store;
            }

            foreach (var host in File.ReadLines(hostsPath))
            {
                var value = host.Trim();
                if (value.Length > 0) store._hosts.Add(value);
            }
            var exceptionsPath = Path.Combine(directory, "exceptions.txt");
            if (File.Exists(exceptionsPath))
            {
                foreach (var host in File.ReadLines(exceptionsPath))
                {
                    var value = host.Trim();
                    if (value.Length > 0) store._exceptions.Add(value);
                }
            }

            var patternsPath = Path.Combine(directory, "patterns.tsv");
            if (File.Exists(patternsPath))
            {
                foreach (var line in File.ReadLines(patternsPath))
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    var parts = line.Split('\t');
                    if (parts.Length < 3) continue;
                    var kind = parts[0].Length > 0 ? parts[0][0] : ' ';
                    var rule = new RulePattern
                    {
                        Kind = kind,
                        Literal = parts[1],
                        RegexSource = parts[2],
                        ThirdParty = parts[3] switch { "1" => true, "0" => false, _ => null },
                        Types = SplitList(parts.Length > 4 ? parts[4] : ""),
                        Domains = SplitList(parts.Length > 5 ? parts[5] : ""),
                        ExcludeDomains = SplitList(parts.Length > 6 ? parts[6] : "")
                    };
                    if (kind == 'e') store._exceptionPatterns.Add(rule);
                    else store._blockPatterns.Add(rule);
                }
            }

            var genericPath = Path.Combine(directory, "cosmetic_generic.txt");
            if (File.Exists(genericPath))
            {
                store.GenericCss = BuildCss(File.ReadLines(genericPath));
            }

            var cosmeticPath = Path.Combine(directory, "cosmetic_domains.tsv");
            if (File.Exists(cosmeticPath))
            {
                var grouped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadLines(cosmeticPath))
                {
                    var tab = line.IndexOf('\t');
                    if (tab <= 0) continue;
                    var domain = line[..tab].Trim().ToLowerInvariant();
                    var selector = line[(tab + 1)..].Trim();
                    if (domain.Length == 0 || selector.Length == 0) continue;
                    if (!grouped.TryGetValue(domain, out var list))
                    {
                        list = new List<string>();
                        grouped[domain] = list;
                    }
                    list.Add(selector);
                }
                foreach (var pair in grouped)
                {
                    store._cosmetic[pair.Key] = pair.Value.ToArray();
                }
            }

            var metaPath = Path.Combine(directory, "meta.json");
            if (File.Exists(metaPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(metaPath));
                if (doc.RootElement.TryGetProperty("generatedAt", out var generated))
                {
                    store.Version = generated.GetString() ?? store.Version;
                }
            }

            store.IsLoaded = store._hosts.Count > 0;
            if (!store.IsLoaded) store.LoadError = "Pacote de filtros vazio.";
        }
        catch (Exception ex)
        {
            store.LoadError = ex.Message;
            store.IsLoaded = false;
        }
        return store;
    }

    public bool IsBlocked(string url, string topHost, string? resourceType, bool thirdParty)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        var host = uri.Host;
        if (SuffixMatch(_exceptions, host)) return false;
        if (SuffixMatch(_hosts, host)) return true;

        foreach (var pattern in _exceptionPatterns)
        {
            if (Matches(pattern, url, topHost, resourceType, thirdParty)) return false;
        }
        foreach (var pattern in _blockPatterns)
        {
            if (Matches(pattern, url, topHost, resourceType, thirdParty)) return true;
        }
        return false;
    }

    private static bool Matches(RulePattern pattern, string url, string topHost, string? resourceType, bool thirdParty)
    {
        if (pattern.Literal.Length > 0 &&
            !url.Contains(pattern.Literal, StringComparison.OrdinalIgnoreCase)) return false;
        if (pattern.ThirdParty.HasValue && pattern.ThirdParty.Value != thirdParty) return false;
        if (pattern.Types.Length > 0)
        {
            if (resourceType is null) return false;
            if (!pattern.Types.Contains(resourceType, StringComparer.OrdinalIgnoreCase)) return false;
        }
        if (pattern.Domains.Length > 0 &&
            !pattern.Domains.Any(d => SuffixMatch(d, topHost))) return false;
        if (pattern.ExcludeDomains.Length > 0 &&
            pattern.ExcludeDomains.Any(d => SuffixMatch(d, topHost))) return false;
        try
        {
            return pattern.GetRegex()?.IsMatch(url) == true;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    public string DomainCss(string host)
    {
        if (string.IsNullOrEmpty(host)) return "";
        var selectors = new List<string>();
        foreach (var suffix in Suffixes(host))
        {
            if (_cosmetic.TryGetValue(suffix, out var values)) selectors.AddRange(values);
        }
        return BuildCss(selectors);
    }

    private static string BuildCss(IEnumerable<string> selectors)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var selector in selectors)
        {
            var value = selector.Trim();
            if (value.Length == 0 || value.Length > 500) continue;
            if (value.Contains('{') || value.Contains('}') || value.Contains('\n') || value.Contains('\r')) continue;
            if (value.StartsWith('@') || value.StartsWith('#')) continue;
            builder.Append(value).Append("{display:none!important}\n");
        }
        return builder.ToString();
    }

    private static string[] SplitList(string value) =>
        string.IsNullOrWhiteSpace(value)
            ? Array.Empty<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IEnumerable<string> Suffixes(string host)
    {
        var labels = host.ToLowerInvariant().Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < labels.Length - 1; i++)
        {
            yield return string.Join('.', labels[i..]);
        }
    }

    private static bool SuffixMatch(HashSet<string> set, string host) =>
        set.Contains(host) || Suffixes(host).Any(set.Contains);

    private static bool SuffixMatch(string domain, string host)
    {
        domain = domain.Trim().TrimStart('.').ToLowerInvariant();
        host = host.ToLowerInvariant();
        return host == domain || host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase);
    }
}
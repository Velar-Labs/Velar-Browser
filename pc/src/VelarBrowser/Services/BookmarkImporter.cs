using System.IO;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using VelarBrowser.Storage;

namespace VelarBrowser.Services;

public sealed record BrowserBookmarkSource(string Name, string Path, bool IsSingleFile);

public sealed record BookmarkImportResult(string Source, int Added, int Skipped, string? Error)
{
    public bool Ok => Error == null;

    public string Summary => Error != null
        ? $"{Source}: {Error}"
        : $"{Source}: {Added} favorito(s) importado(s), {Skipped} já existia(m).";
}

public static partial class BookmarkImporter
{
    private static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string Roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    public static IReadOnlyList<BrowserBookmarkSource> DetectSources()
    {
        var sources = new List<BrowserBookmarkSource>();
        AddChromium(sources, "Google Chrome", Path.Combine(Local, "Google", "Chrome", "User Data"));
        AddChromium(sources, "Microsoft Edge", Path.Combine(Local, "Microsoft", "Edge", "User Data"));
        AddChromium(sources, "Brave", Path.Combine(Local, "BraveSoftware", "Brave-Browser", "User Data"));
        AddChromium(sources, "Vivaldi", Path.Combine(Local, "Vivaldi", "User Data"));
        AddChromium(sources, "Opera", Path.Combine(Roaming, "Opera Software", "Opera Stable"), singleFile: true);
        return sources;
    }

    public static BookmarkImportResult Import(ProfileStore profile, BrowserBookmarkSource source)
    {
        try
        {
            var entries = source.IsSingleFile
                ? ParseChromeJson(source.Path)
                : EnumerateChromiumProfiles(source.Path).SelectMany(ParseChromeJson);
            return Merge(profile, source.Name, entries);
        }
        catch (Exception ex)
        {
            return new BookmarkImportResult(source.Name, 0, 0, ex.Message);
        }
    }

    public static BookmarkImportResult ImportFile(ProfileStore profile, string path)
    {
        try
        {
            var entries = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                ? ParseChromeJson(path)
                : ParseHtml(File.ReadAllText(path));
            return Merge(profile, Path.GetFileName(path), entries);
        }
        catch (Exception ex)
        {
            return new BookmarkImportResult(Path.GetFileName(path), 0, 0, ex.Message);
        }
    }

    private static BookmarkImportResult Merge(
        ProfileStore profile, string source, IEnumerable<(string Url, string Title)> entries)
    {
        var added = 0;
        var skipped = 0;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (url, title) in entries)
        {
            if (!IsWebUrl(url) || !seen.Add(url)) continue;
            if (!profile.AddBookmarkIfMissing(url, string.IsNullOrWhiteSpace(title) ? url : title.Trim()))
            {
                skipped++;
                continue;
            }
            added++;
        }
        if (added > 0) profile.Save();
        return new BookmarkImportResult(source, added, skipped, null);
    }

    private static bool IsWebUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static void AddChromium(
        List<BrowserBookmarkSource> sources, string name, string userData, bool singleFile = false)
    {
        if (singleFile)
        {
            var file = Path.Combine(userData, "Bookmarks");
            if (File.Exists(file)) sources.Add(new BrowserBookmarkSource(name, file, true));
            return;
        }
        if (EnumerateChromiumProfiles(userData).Any()) sources.Add(new BrowserBookmarkSource(name, userData, false));
    }

    private static IEnumerable<string> EnumerateChromiumProfiles(string userData)
    {
        if (!Directory.Exists(userData)) yield break;
        var candidates = new List<string> { Path.Combine(userData, "Default", "Bookmarks") };
        try
        {
            candidates.AddRange(Directory.EnumerateDirectories(userData, "Profile *")
                .Select(dir => Path.Combine(dir, "Bookmarks")));
        }
        catch (IOException)
        {
            // A locked or partially accessible profile simply contributes no candidates.
        }
        foreach (var file in candidates)
        {
            if (File.Exists(file)) yield return file;
        }
    }

    public static IEnumerable<(string Url, string Title)> ParseChromeJson(string path)
    {
        if (!File.Exists(path)) yield break;
        using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });
        if (!document.RootElement.TryGetProperty("roots", out var roots)) yield break;
        foreach (var root in roots.EnumerateObject())
        {
            foreach (var entry in Walk(root.Value)) yield return entry;
        }
    }

    private static IEnumerable<(string Url, string Title)> Walk(JsonElement node)
    {
        if (node.ValueKind != JsonValueKind.Object) yield break;
        if (node.TryGetProperty("type", out var type) && type.GetString() == "url")
        {
            var url = node.TryGetProperty("url", out var u) ? u.GetString() : null;
            var name = node.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (!string.IsNullOrWhiteSpace(url)) yield return (url, name ?? url);
            yield break;
        }
        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }
        foreach (var child in children.EnumerateArray())
        {
            foreach (var entry in Walk(child)) yield return entry;
        }
    }

    public static IEnumerable<(string Url, string Title)> ParseHtml(string html)
    {
        foreach (Match match in AnchorRegex().Matches(html))
        {
            var url = WebUtility.HtmlDecode(match.Groups[1].Value).Trim();
            var title = WebUtility.HtmlDecode(TagRegex().Replace(match.Groups[2].Value, " "));
            title = WhitespaceRegex().Replace(title, " ").Trim();
            if (string.IsNullOrWhiteSpace(url) || url.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (url.StartsWith("chrome://", StringComparison.OrdinalIgnoreCase) ||
                url.StartsWith("place:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            yield return (url, title);
        }
    }

    [GeneratedRegex("<a\\s[^>]*href\\s*=\\s*[\"']([^\"']+)[\"'][^>]*>(.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnchorRegex();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex("\\s+")]
    private static partial Regex WhitespaceRegex();
}

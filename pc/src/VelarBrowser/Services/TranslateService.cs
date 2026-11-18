using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;

namespace VelarBrowser.Services;

// Translates the page in place with Google's own neural translation endpoint. The URL never
// changes, nothing is proxied, and the page keeps its styles, scripts and logins -- the same
// result Brave shows after "translate this page" instead of a wrapped translate.goog copy.
public static class TranslateService
{
    public const int MaxTextLength = 3000;
    private const int MaxBatchItems = 40;
    private const int MaxBatchChars = 6000;
    private const int MaxCachedEntries = 20000;
    private const string Endpoint = "https://translate.googleapis.com/translate_a/t?client=gtx";

    private static readonly HttpClient Http = CreateHttpClient();
    private static readonly ConcurrentDictionary<string, string> Cache = new();

    public sealed record TranslationResult(string[] Texts, int FailedBatches);

    public static bool Supports(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return false;
        if (uri.Host.Length == 0) return false;
        if (uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)
            || uri.Host.EndsWith(".translate.goog", StringComparison.OrdinalIgnoreCase)) return false;
        return uri.Host.Contains('.');
    }

    public static List<(int Start, int Length)> PlanBatches(IReadOnlyList<string> texts)
    {
        var batches = new List<(int, int)>();
        var start = 0;
        var count = 0;
        var chars = 0;
        for (var i = 0; i < texts.Count; i++)
        {
            var length = texts[i]?.Length ?? 0;
            if (count > 0 && (count >= MaxBatchItems || chars + length > MaxBatchChars))
            {
                batches.Add((start, count));
                start = i;
                count = 0;
                chars = 0;
            }
            count++;
            chars += length;
        }
        if (count > 0) batches.Add((start, count));
        return batches;
    }

    // Google answers either [["texto","en"],...] (auto source) or ["texto",...].
    public static string[]? ParseResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            var list = new List<string>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    list.Add(item.GetString() ?? "");
                    continue;
                }
                if (item.ValueKind == JsonValueKind.Array && item.GetArrayLength() > 0
                    && item[0].ValueKind == JsonValueKind.String)
                {
                    list.Add(item[0].GetString() ?? "");
                    continue;
                }
                return null;
            }
            return list.ToArray();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static async Task<TranslationResult> TranslateAsync(IReadOnlyList<string> texts, string target,
        CancellationToken cancel)
    {
        var result = new string[texts.Count];
        var missing = new List<int>();
        for (var i = 0; i < texts.Count; i++)
        {
            var text = texts[i] ?? "";
            if (Cache.TryGetValue(CacheKey(target, text), out var cached)) result[i] = cached;
            else missing.Add(i);
        }
        if (missing.Count == 0) return new TranslationResult(result, 0);

        var pending = missing.Select(i => texts[i] ?? "").ToArray();
        var batches = PlanBatches(pending);
        var failed = 0;
        using var gate = new SemaphoreSlim(3);
        var tasks = batches.Select(async batch =>
        {
            await gate.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                var slice = new string[batch.Length];
                Array.Copy(pending, batch.Start, slice, 0, batch.Length);
                var translated = await RequestAsync(slice, target, cancel).ConfigureAwait(false);
                if (translated is null || translated.Length != batch.Length)
                {
                    Interlocked.Increment(ref failed);
                    return;
                }
                for (var i = 0; i < batch.Length; i++)
                {
                    var index = missing[batch.Start + i];
                    result[index] = translated[i];
                    if (Cache.Count > MaxCachedEntries) Cache.Clear();
                    Cache[CacheKey(target, texts[index] ?? "")] = translated[i];
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                           or InvalidOperationException)
            {
                Interlocked.Increment(ref failed);
            }
            finally
            {
                gate.Release();
            }
        }).ToArray();
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return new TranslationResult(result, failed);
    }

    private static async Task<string[]?> RequestAsync(string[] texts, string target, CancellationToken cancel)
    {
        var fields = new List<KeyValuePair<string, string>>(texts.Length + 2)
        {
            new("sl", "auto"),
            new("tl", target)
        };
        foreach (var text in texts) fields.Add(new("q", text));
        using var content = new FormUrlEncodedContent(fields);
        using var response = await Http.PostAsync(Endpoint, content, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return null;
        var body = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
        var parsed = ParseResponse(body);
        return parsed is { Length: > 0 } && parsed.Length == texts.Length ? parsed : null;
    }

    private static string CacheKey(string target, string text) => target + "\u0001" + text;

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0 Safari/537.36");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("pt-BR,pt;q=0.9,en;q=0.8");
        return client;
    }
}

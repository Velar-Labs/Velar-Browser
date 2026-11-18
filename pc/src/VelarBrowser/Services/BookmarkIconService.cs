using System.IO;
using System.Net.Http;
using System.Windows.Media.Imaging;
using VelarBrowser.Storage;

namespace VelarBrowser.Services;

// Bookmark bars show the site's own logo instead of a letter tile. The icon is fetched
// straight from the site (its /favicon.ico) so no third-party service learns the list.
public static class BookmarkIconService
{
    private const int MaxBytes = 512_000;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task<int> BackfillAsync(ProfileStore profile, Action<int>? progress = null)
    {
        var pending = profile.Bookmarks
            .Where(b => string.IsNullOrWhiteSpace(b.IconFile) || !File.Exists(b.IconFile))
            .Where(b => Uri.TryCreate(b.Url, UriKind.Absolute, out var uri)
                        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            .Take(300)
            .ToList();
        if (pending.Count == 0) return 0;

        await Gate.WaitAsync();
        var saved = 0;
        try
        {
            var folder = Path.Combine(AppPaths.Root, "icons", "bookmarks");
            Directory.CreateDirectory(folder);
            foreach (var bookmark in pending)
            {
                var path = Path.Combine(folder, bookmark.Id + ".png");
                try
                {
                    if (!File.Exists(path))
                    {
                        var uri = new Uri(bookmark.Url);
                        var bytes = await DownloadAsync(new Uri(uri.GetLeftPart(UriPartial.Authority) + "/favicon.ico"));
                        if (bytes is null || !TryWritePng(bytes, path)) continue;
                    }
                    bookmark.IconFile = path;
                    bookmark.ResetIconCache();
                    saved++;
                    progress?.Invoke(saved);
                }
                catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException
                                               or UriFormatException or IOException or UnauthorizedAccessException)
                {
                    // Sites without a reachable favicon keep the letter tile.
                }
            }
            if (saved > 0) profile.Save();
        }
        finally
        {
            Gate.Release();
        }
        return saved;
    }

    private static async Task<byte[]?> DownloadAsync(Uri uri)
    {
        using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode) return null;
        if (response.Content.Headers.ContentLength is > MaxBytes) return null;
        var bytes = await response.Content.ReadAsByteArrayAsync();
        return bytes.Length is > 0 and <= MaxBytes ? bytes : null;
    }

    private static bool TryWritePng(byte[] bytes, string path)
    {
        try
        {
            using var input = new MemoryStream(bytes);
            var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return false;
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(decoder.Frames[0]));
            using var output = File.Create(path);
            encoder.Save(output);
            return true;
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException
                                       or FormatException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

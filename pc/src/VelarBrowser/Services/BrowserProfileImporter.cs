using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using Microsoft.Data.Sqlite;
using Microsoft.Web.WebView2.Core;
using VelarBrowser.Models;
using VelarBrowser.Storage;

namespace VelarBrowser.Services;

// Brings the Brave (or Edge/Chrome) profile into Velar so the same sites stay logged in:
// bookmarks and history come from their JSON/SQLite stores, cookies are decrypted with the
// Windows DPAPI key the source browser itself uses.
public static class BrowserProfileImporter
{
    private const long ChromeEpochOffsetSeconds = 11644473600;

    public sealed record ProfileSource(string Browser, string Name, string UserData, string ProfilePath)
    {
        public string LocalStatePath => Path.Combine(UserData, "Local State");
        public string CookiesPath
        {
            get
            {
                var network = Path.Combine(ProfilePath, "Network", "Cookies");
                return File.Exists(network) ? network : Path.Combine(ProfilePath, "Cookies");
            }
        }
        public string HistoryPath => Path.Combine(ProfilePath, "History");
        public string BookmarksPath => Path.Combine(ProfilePath, "Bookmarks");
        public bool HasCookies => File.Exists(CookiesPath);
        public bool HasHistory => File.Exists(HistoryPath);
        public bool HasBookmarks => File.Exists(BookmarksPath);
        public string DisplayName => Name.Length > 0 && !string.Equals(Name, Browser, StringComparison.OrdinalIgnoreCase)
            ? $"{Browser} — {Name}"
            : Browser;
    }

    public static string MarkerPath => Path.Combine(AppPaths.Root, "import.json");

    public static bool NeedsAutoImport()
    {
        if (!File.Exists(MarkerPath)) return true;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(MarkerPath));
            return doc.RootElement.TryGetProperty("RetryCookies", out var retry) && retry.GetBoolean();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    public static ProfileSource[] DetectSources()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var browsers = new (string Name, string UserData)[]
        {
            ("Brave", Path.Combine(local, "BraveSoftware", "Brave-Browser", "User Data")),
            ("Edge", Path.Combine(local, "Microsoft", "Edge", "User Data")),
            ("Chrome", Path.Combine(local, "Google", "Chrome", "User Data"))
        };
        var sources = new List<ProfileSource>();
        foreach (var (browser, userData) in browsers)
        {
            if (!Directory.Exists(userData)) continue;
            IEnumerable<string> profiles;
            try
            {
                profiles = Directory.EnumerateDirectories(userData)
                    .Where(path =>
                    {
                        var folder = Path.GetFileName(path);
                        return folder == "Default"
                               || folder.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase);
                    })
                    .OrderBy(path => string.Equals(Path.GetFileName(path), "Default",
                        StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(path => path, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var profilePath in profiles)
            {
                var source = new ProfileSource(browser, ReadProfileName(profilePath), userData, profilePath);
                if (source.HasBookmarks || source.HasHistory || source.HasCookies) sources.Add(source);
            }
        }
        return sources.ToArray();
    }

    private static string ReadProfileName(string profilePath)
    {
        try
        {
            var preferences = Path.Combine(profilePath, "Preferences");
            if (File.Exists(preferences))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(preferences));
                if (doc.RootElement.TryGetProperty("profile", out var profile)
                    && profile.TryGetProperty("name", out var name)
                    && name.GetString() is { Length: > 0 } value)
                {
                    return value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // The folder name is still a usable label.
        }
        var folder = Path.GetFileName(profilePath);
        return folder == "Default" ? "Pessoal" : folder;
    }

    private static ProfileSource? FindSource() =>
        DetectSources().FirstOrDefault(c => c.HasCookies || c.HasBookmarks);

    public static async Task<string> RunAsync(ProfileStore profile, CoreWebView2? core, bool force,
        ProfileSource? chosen = null)
    {
        if (!force && !NeedsAutoImport()) return "";
        var source = chosen ?? FindSource();
        if (source is null)
            return force ? "Nenhum perfil do Brave, Edge ou Chrome foi encontrado." : "";

        var bookmarks = new HashSet<string>(profile.Bookmarks.Select(b => b.Url), StringComparer.OrdinalIgnoreCase);
        var historyUrls = new HashSet<string>(profile.History.Select(h => h.Url), StringComparer.OrdinalIgnoreCase);
        int addedBookmarks = 0, addedHistory = 0, addedCookies = 0;

        try
        {
            addedBookmarks = ImportBookmarks(source, profile, bookmarks);
            addedHistory = ImportHistory(source, profile, historyUrls);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException
                                       or JsonException or InvalidOperationException)
        {
            CrashLog.Write("Importação de perfil", ex);
        }

        if (core is not null) addedCookies = await ImportCookiesAsync(core, chosen is null ? null : source);

        if (addedBookmarks > 0 || addedHistory > 0) profile.Save();
        var cookiesPending = addedCookies == 0 && source.HasCookies;
        if (chosen is null)
        {
            cookiesPending = addedCookies == 0 && DetectSources().Any(c => c.HasCookies);
        }
        if (chosen is null)
        {
            try
            {
                File.WriteAllText(MarkerPath, JsonSerializer.Serialize(new
                {
                    Source = source.Browser,
                    At = DateTime.Now,
                    Bookmarks = addedBookmarks,
                    History = addedHistory,
                    Cookies = addedCookies,
                    RetryCookies = cookiesPending
                }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The marker only avoids repeating the import; failing to write it is harmless.
            }
        }

        CrashLog.Note($"Perfil {source.Browser} ({source.Name}) importado: {addedBookmarks} favoritos, " +
                      $"{addedHistory} visitas, {addedCookies} cookies.");
        if (!force) return "";
        if (addedBookmarks == 0 && addedHistory == 0 && addedCookies == 0)
            return cookiesPending
                ? $"Nada novo no {source.Browser}. Para os logins, feche-o e importe de novo — ou entre uma vez no Google dentro do Velar."
                : $"Nada novo para importar do {source.DisplayName}.";
        var hint = cookiesPending
            ? $" Para os logins, feche o {source.Browser} e importe de novo. Se ele usar a proteção nova do Chromium, entre uma vez no Google dentro do Velar: o login fica salvo neste perfil."
            : "";
        return $"Importado do {source.DisplayName}: {addedBookmarks} favoritos, " +
               $"{addedHistory} visitas no histórico e {addedCookies} logins (cookies).{hint}";
    }

    private static int ImportBookmarks(ProfileSource source, ProfileStore profile, HashSet<string> known)
    {
        if (!File.Exists(source.BookmarksPath)) return 0;
        using var doc = JsonDocument.Parse(File.ReadAllText(source.BookmarksPath));
        if (!doc.RootElement.TryGetProperty("roots", out var roots)) return 0;
        var added = 0;
        foreach (var rootName in new[] { "bookmark_bar", "other", "synced" })
        {
            if (!roots.TryGetProperty(rootName, out var root)) continue;
            added += WalkBookmarkNode(root, profile, known, 0);
        }
        return added;
    }

    private static int WalkBookmarkNode(JsonElement node, ProfileStore profile, HashSet<string> known, int depth)
    {
        if (depth > 8) return 0;
        var added = 0;
        if (node.TryGetProperty("type", out var type) && type.GetString() == "url"
            && node.TryGetProperty("url", out var urlElement)
            && urlElement.GetString() is { Length: > 0 } url)
        {
            var title = node.TryGetProperty("name", out var name) ? name.GetString() ?? url : url;
            if ((url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                 || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                && known.Add(url))
            {
                profile.Bookmarks.Add(new Bookmark { Url = url, Title = title });
                added++;
            }
        }
        if (!node.TryGetProperty("children", out var children) || children.ValueKind != JsonValueKind.Array)
            return added;
        foreach (var child in children.EnumerateArray())
            added += WalkBookmarkNode(child, profile, known, depth + 1);
        return added;
    }

    private static int ImportHistory(ProfileSource source, ProfileStore profile, HashSet<string> known)
    {
        if (!File.Exists(source.HistoryPath)) return 0;
        using var copy = new SnapshotFile(source.HistoryPath);
        using var connection = OpenReadOnly(copy.Path);
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT url, title, last_visit_time FROM urls WHERE last_visit_time > 0 " +
            "ORDER BY last_visit_time DESC LIMIT 4000";
        var incoming = new List<HistoryEntry>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var url = reader.IsDBNull(0) ? null : reader.GetString(0);
            if (string.IsNullOrWhiteSpace(url) || !known.Add(url)) continue;
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) continue;
            var title = reader.IsDBNull(1) ? url : reader.GetString(1);
            incoming.Add(new HistoryEntry
            {
                Url = url,
                Title = title,
                VisitedAt = FromChromeTime(reader.GetInt64(2))
            });
        }
        if (incoming.Count == 0) return 0;
        profile.History.AddRange(incoming);
        var ordered = profile.History.OrderByDescending(h => h.VisitedAt).Take(5000).ToList();
        profile.History.Clear();
        profile.History.AddRange(ordered);
        return incoming.Count;
    }

    private static async Task<int> ImportCookiesAsync(CoreWebView2 core, ProfileSource? only)
    {
        // A running Chromium browser locks its cookie database exclusively; try each
        // installed browser and keep whatever is readable.
        var imported = 0;
        foreach (var candidate in only is null ? DetectSources() : new[] { only })
        {
            if (!candidate.HasCookies || !File.Exists(candidate.LocalStatePath)) continue;
            try
            {
                imported += ImportCookiesFrom(candidate, core);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException
                                           or CryptographicException or InvalidOperationException)
            {
                CrashLog.Write($"Importação de cookies ({candidate.Browser})", ex);
            }
        }
        await Task.CompletedTask;
        return imported;
    }

    private static int ImportCookiesFrom(ProfileSource source, CoreWebView2 core)
    {
        var key = ReadMasterKey(source.LocalStatePath);
        if (key is null) return 0;
        using var copy = new SnapshotFile(source.CookiesPath);
        using var connection = OpenReadOnly(copy.Path);
        using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT host_key, name, value, encrypted_value, path, expires_utc, is_secure, is_httponly, samesite " +
            "FROM cookies LIMIT 4000";
        var manager = core.CookieManager;
        var imported = 0;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var host = reader.GetString(0);
            var name = reader.GetString(1);
            var plain = reader.IsDBNull(2) ? "" : reader.GetString(2);
            var encrypted = reader.IsDBNull(3) ? Array.Empty<byte>() : (byte[])reader.GetValue(3);
            var value = string.IsNullOrEmpty(plain) ? DecryptCookie(encrypted, host, key) : plain;
            if (value is null) continue;
            var path = reader.IsDBNull(4) ? "/" : reader.GetString(4);
            var expires = reader.IsDBNull(5) ? 0 : reader.GetInt64(5);
            if (expires > 0 && FromChromeTime(expires) < DateTime.Now) continue;
            try
            {
                var cookie = manager.CreateCookie(name, value, host, path);
                if (expires > 0) cookie.Expires = FromChromeTime(expires);
                if (!reader.IsDBNull(6)) cookie.IsSecure = reader.GetInt32(6) != 0;
                if (!reader.IsDBNull(7)) cookie.IsHttpOnly = reader.GetInt32(7) != 0;
                if (!reader.IsDBNull(8))
                {
                    cookie.SameSite = reader.GetInt32(8) switch
                    {
                        0 => CoreWebView2CookieSameSiteKind.None,
                        1 => CoreWebView2CookieSameSiteKind.Lax,
                        2 => CoreWebView2CookieSameSiteKind.Strict,
                        _ => CoreWebView2CookieSameSiteKind.None
                    };
                }
                manager.AddOrUpdateCookie(cookie);
                imported++;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                           or System.Runtime.InteropServices.COMException)
            {
                // Cookies with unusual domains are skipped; the rest still import.
            }
        }
        return imported;
    }

    private static byte[]? ReadMasterKey(string localStatePath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(localStatePath));
        if (!doc.RootElement.TryGetProperty("os_crypt", out var osCrypt)
            || !osCrypt.TryGetProperty("encrypted_key", out var keyElement)
            || keyElement.GetString() is not { Length: > 0 } base64) return null;
        var raw = Convert.FromBase64String(base64);
        if (raw.Length <= 5) return null;
        var protectedKey = raw[5..];
        try
        {
            return ProtectedData.Unprotect(protectedKey, null, DataProtectionScope.CurrentUser);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static string? DecryptCookie(byte[] encrypted, string host, byte[] key)
    {
        if (encrypted.Length == 0) return null;
        try
        {
            if (encrypted.Length > 3 && encrypted[0] == 'v' && (encrypted[1] == '1')
                && (encrypted[2] == '0' || encrypted[2] == '1'))
            {
                var nonce = encrypted.AsSpan(3, 12);
                var tag = encrypted.AsSpan(encrypted.Length - 16, 16);
                var cipher = encrypted.AsSpan(15, encrypted.Length - 31);
                var plain = new byte[cipher.Length];
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(nonce, cipher, tag, plain);
                return StripHostHash(plain, host);
            }
            if (encrypted.Length > 0 && encrypted[0] == 0x01)
            {
                var plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
                return StripHostHash(plain, host);
            }
            // v20+ (app-bound encryption) cannot be decrypted outside the source browser.
            return null;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return null;
        }
    }

    private static string StripHostHash(byte[] plain, string host)
    {
        if (plain.Length > 32)
        {
            var expected = SHA256.HashData(Encoding.UTF8.GetBytes(host));
            if (plain.AsSpan(0, 32).SequenceEqual(expected))
                return Encoding.UTF8.GetString(plain, 32, plain.Length - 32);
        }
        return Encoding.UTF8.GetString(plain);
    }

    private static DateTime FromChromeTime(long micros)
    {
        var seconds = micros / 1_000_000.0 - ChromeEpochOffsetSeconds;
        if (seconds <= 0) return DateTime.Now;
        return DateTime.SpecifyKind(DateTime.UnixEpoch.AddSeconds(seconds), DateTimeKind.Local);
    }

    private static SqliteConnection OpenReadOnly(string path)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString());
        connection.Open();
        return connection;
    }

    // Brave keeps the database locked while running, so read a snapshot copy instead.
    private sealed class SnapshotFile : IDisposable
    {
        private readonly string _directory;
        public string Path { get; }

        public SnapshotFile(string source)
        {
            _directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "velar-import-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_directory);
            Path = System.IO.Path.Combine(_directory, System.IO.Path.GetFileName(source));
            CopyShared(source, Path);
            foreach (var suffix in new[] { "-wal", "-shm" })
            {
                var sidecar = source + suffix;
                if (File.Exists(sidecar)) CopyShared(sidecar, Path + suffix);
            }
        }

        // The source browser holds these files open; a plain copy is refused until the
        // handle is opened with read/write/delete sharing.
        private static void CopyShared(string source, string destination)
        {
            using var input = new FileStream(source, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            using var output = new FileStream(destination, FileMode.Create, FileAccess.Write,
                FileShare.None);
            input.CopyTo(output);
        }

        public void Dispose()
        {
            try { Directory.Delete(_directory, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using VelarBrowser.Storage;

namespace VelarBrowser.Services;

public sealed record InstalledExtension(
    string Id,
    string Name,
    string Version,
    string Description,
    string? IconPath,
    bool IsEnabled)
{
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "" : "Versão " + Version;

    public string StoreUrl => "https://chromewebstore.google.com/detail/" + Id;
}

public sealed partial class ExtensionService
{
    private static readonly HttpClient Http = CreateHttp();
    private CoreWebView2Profile? _profile;

    public ExtensionService() : this(Path.Combine(AppPaths.Root, "Extensions"))
    {
    }

    public ExtensionService(string root) => Root = root;

    public string Root { get; }
    public bool IsReady => _profile != null;

    public void Attach(CoreWebView2 core)
    {
        _profile = core.Profile;
        Directory.CreateDirectory(Root);
    }

    public async Task<IReadOnlyList<InstalledExtension>> ListAsync()
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var list = await profile.GetBrowserExtensionsAsync();
        return list
            .Select(e =>
            {
                var manifest = ReadManifest(e.Id);
                var name = string.IsNullOrWhiteSpace(e.Name) ? e.Id : e.Name;
                return new InstalledExtension(
                    e.Id,
                    name,
                    manifest.Version,
                    manifest.Description,
                    manifest.IconPath,
                    e.IsEnabled);
            })
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private (string Version, string Description, string? IconPath) ReadManifest(string id)
    {
        var sidecar = Path.Combine(Root, "meta-" + id + ".json");
        if (File.Exists(sidecar))
        {
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(sidecar));
                var root = doc.RootElement;
                var icon = root.TryGetProperty("iconPath", out var i) ? i.GetString() : null;
                if (icon is not null && !File.Exists(icon)) icon = null;
                return (
                    root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "",
                    root.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "",
                    icon);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // Fall through to the unpacked folder, when present.
            }
        }
        return ReadFolderManifest(Path.Combine(Root, id));
    }

    private (string Version, string Description, string? IconPath) ReadFolderManifest(string folder)
    {
        var manifestPath = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifestPath)) return ("", "", null);
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = doc.RootElement;
            var version = root.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "";
            var description = root.TryGetProperty("description", out var d) ? d.GetString() ?? "" : "";
            var defaultLocale = root.TryGetProperty("default_locale", out var loc) ? loc.GetString() : null;
            description = ResolveLocalizedMessage(folder, description, defaultLocale);
            string? icon = null;
            if (root.TryGetProperty("icons", out var icons) && icons.ValueKind == JsonValueKind.Object)
            {
                var best = icons.EnumerateObject()
                    .Select(p => (Size: int.TryParse(p.Name, out var size) ? size : 0, File: p.Value.GetString()))
                    .Where(p => !string.IsNullOrWhiteSpace(p.File))
                    .OrderByDescending(p => p.Size)
                    .FirstOrDefault();
                if (best.File is { } relative)
                {
                    var full = Path.GetFullPath(Path.Combine(folder,
                        relative.Replace('/', Path.DirectorySeparatorChar)));
                    if (File.Exists(full)) icon = full;
                }
            }
            return (version, description, icon);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return ("", "", null);
        }
    }

    // WebView2 assigns its own profile id for unpacked folders, so the card metadata is
    // recorded once at install time instead of being looked up by the store id.
    private void WriteMetaSidecar(string extensionId, string folder)
    {
        try
        {
            var (version, description, icon) = ReadFolderManifest(folder);
            string? iconCopy = null;
            if (icon is not null)
            {
                var icons = Path.Combine(Root, "icons");
                Directory.CreateDirectory(icons);
                iconCopy = Path.Combine(icons, extensionId + Path.GetExtension(icon));
                File.Copy(icon, iconCopy, overwrite: true);
            }
            var payload = JsonSerializer.Serialize(new
            {
                version,
                description,
                iconPath = iconCopy
            });
            File.WriteAllText(Path.Combine(Root, "meta-" + extensionId + ".json"), payload);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Metadata is cosmetic; the extension stays installed.
        }
    }

    // Manifests often carry "__MSG_key__" placeholders resolved from _locales/<locale>/messages.json.
    private static string ResolveLocalizedMessage(string folder, string value, string? defaultLocale)
    {
        if (!value.StartsWith("__MSG_", StringComparison.Ordinal) || !value.EndsWith("__", StringComparison.Ordinal))
        {
            return value;
        }
        var key = value[6..^2];
        var locales = new List<string>();
        if (!string.IsNullOrWhiteSpace(defaultLocale)) locales.Add(defaultLocale);
        locales.AddRange(new[] { "pt_BR", "pt", "en", "en_US" });
        foreach (var locale in locales.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var messagesPath = Path.Combine(folder, "_locales", locale, "messages.json");
            if (!File.Exists(messagesPath)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(messagesPath));
                if (doc.RootElement.TryGetProperty(key, out var entry) &&
                    entry.TryGetProperty("message", out var message))
                {
                    return message.GetString() ?? "";
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // Try the next locale.
            }
        }
        return "";
    }

    public async Task<string> InstallFromFolderAsync(string folder)
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
        {
            throw new InvalidOperationException("A pasta escolhida não contém um manifest.json de extensão.");
        }
        var extension = await profile.AddBrowserExtensionAsync(folder);
        var target = Path.Combine(Root, extension.Id);
        if (!string.Equals(
                Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar),
                Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar),
                StringComparison.OrdinalIgnoreCase))
        {
            try { CopyDirectory(folder, target); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The extension is installed; keeping a local copy only feeds the card details.
            }
        }
        return string.IsNullOrWhiteSpace(extension.Name) ? extension.Id : extension.Name;
    }

    private static void CopyDirectory(string source, string target)
    {
        Directory.CreateDirectory(target);
        foreach (var file in Directory.GetFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
        foreach (var directory in Directory.GetDirectories(source))
        {
            CopyDirectory(directory, Path.Combine(target, Path.GetFileName(directory)));
        }
    }

    public async Task<string> InstallFromWebStoreAsync(string urlOrId)
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var id = ParseExtensionId(urlOrId)
                 ?? throw new ArgumentException("Informe o link da Chrome Web Store ou o ID de 32 letras da extensão.");
        var crx = await DownloadCrxAsync(id);
        var folder = Path.Combine(Root, id);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        UnpackCrx(crx, folder);
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
        {
            Directory.Delete(folder, recursive: true);
            throw new InvalidOperationException("O pacote baixado não contém um manifest.json válido.");
        }
        var extension = await profile.AddBrowserExtensionAsync(folder);
        // WebView2 assigns its own profile id to unpacked folders; keep the cache under that id
        // so the card can read version, description and icon from the manifest.
        var loadedFolder = Path.Combine(Root, extension.Id);
        if (!string.Equals(extension.Id, id, StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                if (!Directory.Exists(loadedFolder)) Directory.Move(folder, loadedFolder);
                else Directory.Delete(folder, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try
                {
                    CopyDirectory(folder, loadedFolder);
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception copyEx) when (copyEx is IOException or UnauthorizedAccessException)
                {
                    // The extension is installed; the cache only feeds the card details.
                }
            }
        }
        return string.IsNullOrWhiteSpace(extension.Name) ? extension.Id : extension.Name;
    }

    public async Task RemoveAsync(string id)
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var list = await profile.GetBrowserExtensionsAsync();
        var extension = list.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (extension != null) await extension.RemoveAsync();
        var folder = Path.Combine(Root, id);
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // The profile may still hold a file handle; the extension itself is already removed.
        }
    }

    public async Task SetEnabledAsync(string id, bool enabled)
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var list = await profile.GetBrowserExtensionsAsync();
        var extension = list.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (extension != null) await extension.EnableAsync(enabled);
    }

    public async Task ClearCookiesAndCacheAsync()
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        await profile.ClearBrowsingDataAsync(
            CoreWebView2BrowsingDataKinds.Cookies |
            CoreWebView2BrowsingDataKinds.DiskCache |
            CoreWebView2BrowsingDataKinds.CacheStorage |
            CoreWebView2BrowsingDataKinds.ServiceWorkers |
            CoreWebView2BrowsingDataKinds.AllDomStorage);
    }

    public static CoreWebView2EnvironmentOptions CreateOptions() =>
        new() { AreBrowserExtensionsEnabled = true };

    public static string? ParseExtensionId(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        var match = ExtensionIdRegex().Match(input.Trim());
        return match.Success ? match.Value : null;
    }

    private static async Task<byte[]> DownloadCrxAsync(string id)
    {
        var url = "https://clients2.google.com/service/update2/crx?response=redirect" +
                  "&os=win&arch=x86_64&nacl_arch=x86-64&prod=chromium&prodchannel=stable" +
                  "&prodversion=141.0.0.0&acceptformat=crx2,crx3" +
                  "&x=id%3D" + Uri.EscapeDataString(id) + "%26uc";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36");
        using var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException($"A Chrome Web Store respondeu {(int)response.StatusCode}. " +
                                                "Confira o link ou tente instalar por pasta.");
        }
        var bytes = await response.Content.ReadAsByteArrayAsync();
        if (bytes.Length < 16 || bytes[0] != 'C' || bytes[1] != 'r' || bytes[2] != '2' || bytes[3] != '4')
        {
            throw new InvalidOperationException("A loja não devolveu um pacote CRX válido para esta extensão.");
        }
        return bytes;
    }

    public static void UnpackCrx(string crxPath, string destination) =>
        UnpackCrx(File.ReadAllBytes(crxPath), destination);

    public static void UnpackCrx(byte[] crx, string destination)
    {
        if (crx.Length < 16 || crx[0] != 'C' || crx[1] != 'r' || crx[2] != '2' || crx[3] != '4')
        {
            throw new InvalidDataException("Arquivo CRX inválido.");
        }
        var version = BitConverter.ToUInt32(crx, 4);
        var zipOffset = version switch
        {
            3 => 12 + (int)BitConverter.ToUInt32(crx, 8),
            2 => 16 + (int)BitConverter.ToUInt32(crx, 8) + (int)BitConverter.ToUInt32(crx, 12),
            _ => throw new InvalidDataException($"Versão de CRX não suportada: {version}.")
        };
        if (zipOffset < 16 || zipOffset >= crx.Length)
        {
            throw new InvalidDataException("Cabeçalho CRX inconsistente.");
        }
        using var stream = new MemoryStream(crx, zipOffset, crx.Length - zipOffset, writable: false);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var root = Path.GetFullPath(destination);
        Directory.CreateDirectory(root);
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;
        foreach (var entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue;
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', Path.DirectorySeparatorChar)));
            if (!target.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("O pacote contém um caminho fora da pasta de destino.");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
    }

    private static HttpClient CreateHttp()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/141.0.0.0 Safari/537.36");
        return client;
    }

    [GeneratedRegex("[a-p]{32}")]
    private static partial Regex ExtensionIdRegex();
}

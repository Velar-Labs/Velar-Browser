using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Web.WebView2.Core;
using VelarBrowser.Storage;

namespace VelarBrowser.Services;

public sealed record InstalledExtension(string Id, string Name, bool IsEnabled);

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
            .Select(e => new InstalledExtension(e.Id, string.IsNullOrWhiteSpace(e.Name) ? e.Id : e.Name, e.IsEnabled))
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<string> InstallFromFolderAsync(string folder)
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
        {
            throw new InvalidOperationException("A pasta escolhida não contém um manifest.json de extensão.");
        }
        var extension = await profile.AddBrowserExtensionAsync(folder);
        return string.IsNullOrWhiteSpace(extension.Name) ? extension.Id : extension.Name;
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
        return string.IsNullOrWhiteSpace(extension.Name) ? id : extension.Name;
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

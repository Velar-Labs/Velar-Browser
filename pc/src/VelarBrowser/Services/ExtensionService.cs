using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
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
    bool IsEnabled,
    string? PopupUrl = null,
    string? OptionsUrl = null,
    bool Pinned = true)
{
    public string Initial => string.IsNullOrEmpty(Name) ? "?" : Name[..1].ToUpperInvariant();

    public string PinGlyph => Pinned ? "\uE840" : "\uE842";

    public string VersionText => string.IsNullOrWhiteSpace(Version) ? "" : "Versão " + Version;

    public string StoreUrl => "https://chromewebstore.google.com/detail/" + Id;

    public bool HasPopup => !string.IsNullOrWhiteSpace(PopupUrl);

    public bool HasOptions => !string.IsNullOrWhiteSpace(OptionsUrl);
}

public sealed partial class ExtensionService
{
    private static readonly HttpClient Http = CreateHttp();
    private const string IgnoreMarker = ".velar-ignored";

    // Components WebView2 ships itself; they are not user extensions and must not be removable.
    private static readonly HashSet<string> InternalIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "mhjfbmdgcfjbbpaeojofohoefgiehjai", // Microsoft Edge PDF Viewer
        "dgiklkfkllikcanfonkcabmbdfmgleag"  // Microsoft Clipboard Extension
    };

    private readonly SemaphoreSlim _gate = new(1, 1);
    private CoreWebView2Profile? _profile;
    private Task? _restoreTask;

    private sealed class ExtensionRecord
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Folder { get; set; } = "";
        public bool Enabled { get; set; } = true;
        public bool Pinned { get; set; } = true;
        public DateTime InstalledAt { get; set; } = DateTime.Now;
    }

    public ExtensionService() : this(Path.Combine(AppPaths.Root, "Extensions"))
    {
    }

    public ExtensionService(string root) => Root = root;

    public string Root { get; }
    public bool IsReady => _profile != null;

    // Raised after the registry is reconciled or an extension is installed, removed or toggled.
    public event EventHandler? Changed;

    private string RegistryPath => Path.Combine(Root, "installed.json");

    public void Attach(CoreWebView2 core)
    {
        _profile = core.Profile;
        Directory.CreateDirectory(Root);
        _restoreTask ??= RestoreInstalledAsync();
    }

    // WebView2 keeps extension registrations in the profile, but an update or a moved folder can
    // drop them. Re-adding from the stable local copy on every start makes them survive restarts.
    private async Task RestoreInstalledAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_profile is null) return;
            var extensions = await _profile.GetBrowserExtensionsAsync();
            var installed = extensions.Select(e => e.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var registry = LoadRegistry();
            var changed = ReconcileRegistry(registry);
            var duplicates = DeduplicateFolders(registry, installed);
            changed |= duplicates.Count > 0;
            foreach (var duplicateId in duplicates)
            {
                var duplicate = extensions.FirstOrDefault(e =>
                    string.Equals(e.Id, duplicateId, StringComparison.OrdinalIgnoreCase));
                if (duplicate == null) continue;
                try { await duplicate.RemoveAsync(); }
                catch (Exception ex) when (ex is InvalidOperationException
                                               or System.Runtime.InteropServices.COMException)
                {
                    // A leftover duplicate is harmless; the kept copy stays active.
                }
            }
            foreach (var record in registry.ToList())
            {
                if (!Directory.Exists(record.Folder))
                {
                    registry.Remove(record);
                    changed = true;
                    continue;
                }
                var identity = ReadManifestIdentity(record.Folder);
                if (identity.Length > 0)
                {
                    var manifestName = identity.Split('|')[0];
                    if (!string.IsNullOrWhiteSpace(manifestName)
                        && !string.Equals(record.Name, manifestName, StringComparison.Ordinal))
                    {
                        record.Name = manifestName;
                        changed = true;
                    }
                }
                if (string.IsNullOrWhiteSpace(record.Id) || installed.Contains(record.Id)) continue;
                try
                {
                    var extension = await _profile.AddBrowserExtensionAsync(record.Folder);
                    if (!string.Equals(extension.Id, record.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        record.Id = extension.Id;
                        changed = true;
                    }
                    if (!record.Enabled) await extension.EnableAsync(false);
                    installed.Add(extension.Id);
                    WriteMetaSidecar(extension.Id, record.Folder);
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException
                                               or System.Runtime.InteropServices.COMException or IOException)
                {
                    // Keep the record so the next start tries again; the settings page shows the error.
                }
            }
            if (changed) SaveRegistry(registry);
            CrashLog.Note("Extensões carregadas: " + string.Join(", ",
                extensions.Select(e => e.Id + (e.IsEnabled ? "" : " (off)"))));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            CrashLog.Write("Extensões", ex);
        }
        finally
        {
            _gate.Release();
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task EnsureRestoredAsync()
    {
        if (_restoreTask != null) await _restoreTask;
    }

    // Older builds only had the unpacked folder, so rebuild the registry from the manifests and
    // the extension id (manifest key or the id WebView2 derives from the folder path).
    private bool ReconcileRegistry(List<ExtensionRecord> registry)
    {
        var changed = false;
        if (!Directory.Exists(Root)) return changed;
        foreach (var folder in Directory.GetDirectories(Root))
        {
            if (!File.Exists(Path.Combine(folder, "manifest.json"))) continue;
            if (File.Exists(Path.Combine(folder, IgnoreMarker))) continue;
            if (registry.Any(r => string.Equals(Path.GetFullPath(r.Folder), Path.GetFullPath(folder),
                    StringComparison.OrdinalIgnoreCase))) continue;
            var id = TryReadManifestKeyId(folder) ?? ComputeFolderId(folder);
            if (id is null) continue;
            registry.Add(new ExtensionRecord
            {
                Id = id,
                Folder = Path.GetFullPath(folder),
                Name = ReadManifestIdentity(folder) is { Length: > 0 } identity
                    ? identity.Split('|')[0]
                    : Path.GetFileName(folder)
            });
            if (!File.Exists(Path.Combine(Root, "meta-" + id + ".json")))
            {
                WriteMetaSidecar(id, folder);
            }
            changed = true;
        }
        return changed;
    }

    // A previous install could leave two copies of the same extension on disk; keep the one the
    // profile already knows about, drop the duplicate from the registry and mark its folder so a
    // later scan does not register it again.
    private List<string> DeduplicateFolders(List<ExtensionRecord> registry, HashSet<string> installed)
    {
        var removedIds = new List<string>();
        var groups = registry
            .Where(r => File.Exists(Path.Combine(r.Folder, "manifest.json")))
            .GroupBy(r => ReadManifestIdentity(r.Folder), StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Key.Length > 0 && g.Count() > 1)
            .ToList();
        foreach (var group in groups)
        {
            var keep = group.FirstOrDefault(r => installed.Contains(r.Id)) ?? group.First();
            foreach (var record in group.Where(r => !ReferenceEquals(r, keep)).ToList())
            {
                registry.Remove(record);
                if (installed.Contains(record.Id)) removedIds.Add(record.Id);
                try { File.WriteAllText(Path.Combine(record.Folder, IgnoreMarker), ""); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The folder may be read-only; the extension is still removed from the registry.
                }
            }
        }
        return removedIds;
    }

    private static string ReadManifestIdentity(string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            var root = doc.RootElement;
            var name = root.TryGetProperty("name", out var n) ? n.GetString() : null;
            if (string.IsNullOrWhiteSpace(name)) return "";
            if (name.StartsWith("__MSG_", StringComparison.Ordinal))
            {
                var locale = root.TryGetProperty("default_locale", out var loc) ? loc.GetString() : null;
                name = ResolveLocalizedMessage(folder, name, locale);
            }
            if (string.IsNullOrWhiteSpace(name)) return "";
            var version = root.TryGetProperty("version", out var v) ? v.GetString() : "";
            return name.Trim() + "|" + version;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException
                                       or UnauthorizedAccessException)
        {
            return "";
        }
    }

    // WebView2 derives ids for unpacked extensions from SHA-256 of the absolute path encoded as
    // UTF-16LE, with each hex nibble mapped to a-p. Reproducing it lets older installs be repaired.
    private static string? ComputeFolderId(string folder)
    {
        try
        {
            var full = Path.GetFullPath(folder);
            var hash = SHA256.HashData(Encoding.Unicode.GetBytes(full));
            var chars = new char[32];
            for (var i = 0; i < 16; i++)
            {
                chars[i * 2] = (char)('a' + (hash[i] >> 4));
                chars[i * 2 + 1] = (char)('a' + (hash[i] & 0xF));
            }
            return new string(chars);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string? TryReadManifestKeyId(string folder)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "manifest.json")));
            if (!doc.RootElement.TryGetProperty("key", out var key) || key.GetString() is not { } value)
            {
                return null;
            }
            var bytes = Convert.FromBase64String(value);
            var hash = SHA256.HashData(bytes);
            var chars = new char[32];
            for (var i = 0; i < 16; i++)
            {
                chars[i * 2] = (char)('a' + (hash[i] >> 4));
                chars[i * 2 + 1] = (char)('a' + (hash[i] & 0xF));
            }
            return new string(chars);
        }
        catch (Exception ex) when (ex is IOException or JsonException or FormatException
                                       or InvalidOperationException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private List<ExtensionRecord> LoadRegistry()
    {
        try
        {
            if (!File.Exists(RegistryPath)) return new List<ExtensionRecord>();
            return JsonSerializer.Deserialize<List<ExtensionRecord>>(File.ReadAllText(RegistryPath))
                   ?? new List<ExtensionRecord>();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new List<ExtensionRecord>();
        }
    }

    private void SaveRegistry(List<ExtensionRecord> registry)
    {
        try
        {
            Directory.CreateDirectory(Root);
            var temp = RegistryPath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(registry,
                new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, RegistryPath, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The profile copy still works for the current session.
        }
    }

    private void RecordInstalled(CoreWebView2BrowserExtension extension, string folder)
    {
        var registry = LoadRegistry();
        var full = Path.GetFullPath(folder);
        var previous = registry.FirstOrDefault(r =>
            string.Equals(r.Id, extension.Id, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFullPath(r.Folder), full, StringComparison.OrdinalIgnoreCase));
        registry.RemoveAll(r => string.Equals(r.Id, extension.Id, StringComparison.OrdinalIgnoreCase)
                                || string.Equals(Path.GetFullPath(r.Folder), full,
                                    StringComparison.OrdinalIgnoreCase));
        registry.Add(new ExtensionRecord
        {
            Id = extension.Id,
            Name = extension.Name,
            Folder = full,
            Enabled = extension.IsEnabled,
            Pinned = previous?.Pinned ?? true
        });
        SaveRegistry(registry);
    }

    public async Task<IReadOnlyList<InstalledExtension>> ListAsync()
    {
        AddRestoreRetry();
        await EnsureRestoredAsync();
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var list = await profile.GetBrowserExtensionsAsync();
        var registry = LoadRegistry();
        return list
            .Where(e => !InternalIds.Contains(e.Id))
            .Select(e =>
            {
                var manifest = ReadManifest(e.Id);
                var pages = ReadPageUrls(e.Id);
                var name = string.IsNullOrWhiteSpace(e.Name) ? e.Id : e.Name;
                var record = registry.FirstOrDefault(r =>
                    string.Equals(r.Id, e.Id, StringComparison.OrdinalIgnoreCase));
                return new InstalledExtension(
                    e.Id,
                    name,
                    manifest.Version,
                    manifest.Description,
                    manifest.IconPath,
                    e.IsEnabled,
                    pages.PopupUrl,
                    pages.OptionsUrl,
                    record?.Pinned ?? true);
            })
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    private void AddRestoreRetry()
    {
        if (_restoreTask == null && _profile != null) _restoreTask = RestoreInstalledAsync();
    }

    // The extension's own popup and options page give the real action UI (uBlock, tradutor,
    // QuillBot...). WebView2 serves them under chrome-extension://<profile-id>/.
    private (string? PopupUrl, string? OptionsUrl) ReadPageUrls(string id)
    {
        var folder = LoadRegistry()
            .FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase))?.Folder
            ?? Path.Combine(Root, id);
        var manifestPath = Path.Combine(folder, "manifest.json");
        if (!File.Exists(manifestPath)) return (null, null);
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = doc.RootElement;
            var popup = ReadDefaultPopup(root, "action")
                        ?? ReadDefaultPopup(root, "browser_action")
                        ?? ReadDefaultPopup(root, "page_action");
            string? options = root.TryGetProperty("options_page", out var page) ? page.GetString() : null;
            if (string.IsNullOrWhiteSpace(options)
                && root.TryGetProperty("options_ui", out var ui)
                && ui.ValueKind == JsonValueKind.Object
                && ui.TryGetProperty("page", out var uiPage))
            {
                options = uiPage.GetString();
            }
            return (ChromeExtensionUrl(id, popup), ChromeExtensionUrl(id, options));
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return (null, null);
        }
    }

    private static string? ReadDefaultPopup(JsonElement root, string property) =>
        root.TryGetProperty(property, out var action)
        && action.ValueKind == JsonValueKind.Object
        && action.TryGetProperty("default_popup", out var popup)
            ? popup.GetString()
            : null;

    private static string? ChromeExtensionUrl(string id, string? relative) =>
        string.IsNullOrWhiteSpace(relative) ? null : $"chrome-extension://{id}/{relative.TrimStart('/')}";

    private (string Version, string Description, string? IconPath) ReadManifest(string id)
    {        var sidecar = Path.Combine(Root, "meta-" + id + ".json");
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
        await EnsureRestoredAsync();
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
        {
            throw new InvalidOperationException("A pasta escolhida não contém um manifest.json de extensão.");
        }
        // Install from a stable copy inside the profile so the extension survives the original
        // folder being moved or deleted.
        var target = Path.GetFullPath(folder);
        if (!IsInsideRoot(target))
        {
            target = UniqueFolder(Path.Combine(Root, UnpackedName(folder)));
            CopyDirectory(folder, target);
        }
        var extension = await profile.AddBrowserExtensionAsync(target);
        WriteMetaSidecar(extension.Id, target);
        RecordInstalled(extension, target);
        Changed?.Invoke(this, EventArgs.Empty);
        return string.IsNullOrWhiteSpace(extension.Name) ? extension.Id : extension.Name;
    }

    private bool IsInsideRoot(string path)
    {
        var root = Path.GetFullPath(Root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static string UnpackedName(string folder)
    {
        var name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrWhiteSpace(name)) name = "extension";
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '-');
        return name;
    }

    private static string UniqueFolder(string preferred)
    {
        if (!Directory.Exists(preferred)) return preferred;
        for (var i = 2; ; i++)
        {
            var candidate = preferred + "-" + i;
            if (!Directory.Exists(candidate)) return candidate;
        }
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
        await EnsureRestoredAsync();
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var id = ParseExtensionId(urlOrId)
                 ?? throw new ArgumentException("Informe o link da Chrome Web Store ou o ID de 32 letras da extensão.");
        var crx = await DownloadCrxAsync(id);
        VerifyCrxSignature(crx, id);
        var folder = Path.Combine(Root, id);
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        UnpackCrx(crx, folder);
        if (!File.Exists(Path.Combine(folder, "manifest.json")))
        {
            Directory.Delete(folder, recursive: true);
            throw new InvalidOperationException("O pacote baixado não contém um manifest.json válido.");
        }
        // Chrome derives the extension id from the package public key. Writing that key into the
        // manifest keeps the store id (and every page that references it) stable in WebView2.
        if (TryReadCrxPublicKey(crx) is { } publicKey)
        {
            InjectManifestKey(folder, publicKey, id);
        }
        var extension = await profile.AddBrowserExtensionAsync(folder);
        // The folder stays where it is: WebView2 re-registers the extension from this path on the
        // next start, so moving it would leave a dangling registration.
        WriteMetaSidecar(extension.Id, folder);
        if (!string.Equals(extension.Id, id, StringComparison.OrdinalIgnoreCase))
        {
            WriteMetaSidecar(id, folder);
        }
        RecordInstalled(extension, folder);
        Changed?.Invoke(this, EventArgs.Empty);
        return string.IsNullOrWhiteSpace(extension.Name) ? extension.Id : extension.Name;
    }

    public async Task RemoveAsync(string id)
    {
        await EnsureRestoredAsync();
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var list = await profile.GetBrowserExtensionsAsync();
        var extension = list.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (extension != null) await extension.RemoveAsync();
        var registry = LoadRegistry();
        var record = registry.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
        if (record != null)
        {
            registry.Remove(record);
            SaveRegistry(registry);
            if (IsInsideRoot(record.Folder))
            {
                try
                {
                    if (Directory.Exists(record.Folder)) Directory.Delete(record.Folder, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The profile may still hold a file handle; the extension itself is removed.
                }
            }
        }
        var folder = Path.Combine(Root, id);
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            var sidecar = Path.Combine(Root, "meta-" + id + ".json");
            if (File.Exists(sidecar)) File.Delete(sidecar);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The extension itself is already removed.
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetEnabledAsync(string id, bool enabled)
    {
        await EnsureRestoredAsync();
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        var list = await profile.GetBrowserExtensionsAsync();
        var extension = list.FirstOrDefault(e => string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase));
        if (extension != null) await extension.EnableAsync(enabled);
        var registry = LoadRegistry();
        var record = registry.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
        if (record != null && record.Enabled != enabled)
        {
            record.Enabled = enabled;
            SaveRegistry(registry);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task SetPinnedAsync(string id, bool pinned)
    {
        await EnsureRestoredAsync();
        var registry = LoadRegistry();
        var record = registry.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.OrdinalIgnoreCase));
        if (record is null) return;
        if (record.Pinned == pinned) return;
        record.Pinned = pinned;
        SaveRegistry(registry);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task ClearCookiesAndCacheAsync()
    {
        var profile = _profile ?? throw new InvalidOperationException("O navegador ainda não iniciou.");
        await profile.ClearBrowsingDataAsync(
            CoreWebView2BrowsingDataKinds.Cookies |
            CoreWebView2BrowsingDataKinds.DiskCache |
            CoreWebView2BrowsingDataKinds.CacheStorage |
            CoreWebView2BrowsingDataKinds.ServiceWorkers |
            CoreWebView2BrowsingDataKinds.AllDomStorage |
            CoreWebView2BrowsingDataKinds.IndexedDb |
            CoreWebView2BrowsingDataKinds.FileSystems);
    }

    public static CoreWebView2EnvironmentOptions CreateOptions() =>
        new()
        {
            AreBrowserExtensionsEnabled = true,
            // Cap renderer processes to keep RAM low; site isolation stays on.
            AdditionalBrowserArguments = "--renderer-process-limit=4"
        };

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

    // CRX2 stores the signing public key right after the header; CRX3 keeps it inside the
    // sha256_with_rsa proof of the signed header protobuf.
    private static byte[]? TryReadCrxPublicKey(byte[] crx)
    {
        if (crx.Length < 16) return null;
        var version = BitConverter.ToUInt32(crx, 4);
        if (version == 2)
        {
            var keyLength = (int)BitConverter.ToUInt32(crx, 8);
            if (keyLength <= 0 || 16 + keyLength > crx.Length) return null;
            return crx.AsSpan(16, keyLength).ToArray();
        }
        if (version != 3) return null;
        var headerLength = (int)BitConverter.ToUInt32(crx, 8);
        if (headerLength <= 0 || 12 + headerLength > crx.Length) return null;
        var proof = ReadProtobufField(crx.AsSpan(12, headerLength), 2);
        return proof is null ? null : ReadProtobufField(proof, 1);
    }

    // Store packages are signed over the whole payload. Rejecting anything whose signature
    // does not verify, or whose key does not hash to the requested id, keeps a tampered or
    // substituted download from reaching the extension folder.
    public static void VerifyCrxSignature(byte[] crx, string expectedId)
    {
        if (crx.Length < 16 || crx[0] != 'C' || crx[1] != 'r' || crx[2] != '2' || crx[3] != '4')
        {
            throw new InvalidDataException("Arquivo CRX inválido.");
        }
        var version = BitConverter.ToUInt32(crx, 4);
        if (version == 3)
        {
            var headerLength = (int)BitConverter.ToUInt32(crx, 8);
            if (headerLength <= 0 || 12 + headerLength >= crx.Length)
            {
                throw new InvalidDataException("Cabeçalho CRX3 inconsistente.");
            }
            var header = crx.AsSpan(12, headerLength);
            var payload = crx.AsSpan(12 + headerLength);
            var signedData = ReadProtobufField(header, 10000)
                             ?? throw new InvalidOperationException("O pacote não traz os dados assinados do CRX3.");
            var crxId = ReadProtobufField(signedData, 1);
            // Chromium signs the prefix, signed_header_data and archive; the key proofs are
            // not part of the signed bytes. The context is exactly 16 bytes and ends in NUL.
            var prefix = Encoding.ASCII.GetBytes("CRX3 SignedData\0");
            var preimage = new byte[prefix.Length + 4 + signedData.Length + payload.Length];
            prefix.CopyTo(preimage, 0);
            BitConverter.TryWriteBytes(preimage.AsSpan(prefix.Length, 4), (uint)signedData.Length);
            signedData.CopyTo(preimage.AsSpan(prefix.Length + 4));
            payload.CopyTo(preimage.AsSpan(prefix.Length + 4 + signedData.Length));
            foreach (var proof in ReadProtobufFields(header, 2))
            {
                var key = ReadProtobufField(proof, 1);
                var signature = ReadProtobufField(proof, 2);
                if (key is null || signature is null) continue;
                if (!string.Equals(ComputeExtensionId(key), expectedId, StringComparison.OrdinalIgnoreCase)) continue;
                if (crxId is null || !crxId.AsSpan().SequenceEqual(SHA256.HashData(key).AsSpan(0, 16))) continue;
                if (VerifyRsa(key, signature, preimage, HashAlgorithmName.SHA256)) return;
            }
            throw new InvalidOperationException(
                "A assinatura do pacote não corresponde à extensão pedida.");
        }
        if (version == 2)
        {
            var keyLength = (int)BitConverter.ToUInt32(crx, 8);
            var signatureLength = (int)BitConverter.ToUInt32(crx, 12);
            if (keyLength <= 0 || signatureLength <= 0 || 16 + keyLength + signatureLength >= crx.Length)
            {
                throw new InvalidDataException("Cabeçalho CRX2 inconsistente.");
            }
            var key = crx.AsSpan(16, keyLength);
            var signature = crx.AsSpan(16 + keyLength, signatureLength);
            if (!string.Equals(ComputeExtensionId(key.ToArray()), expectedId, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("A assinatura do pacote não corresponde à extensão pedida.");
            }
            var payload = crx.AsSpan(16 + keyLength + signatureLength).ToArray();
            if (VerifyRsa(key.ToArray(), signature.ToArray(), payload, HashAlgorithmName.SHA1)) return;
            throw new InvalidOperationException("A assinatura do pacote não confere.");
        }
        throw new InvalidDataException($"Versão de CRX não suportada: {version}.");
    }

    private static bool VerifyRsa(byte[] key, byte[] signature, byte[] data, HashAlgorithmName hash)
    {
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(key, out _);
            return rsa.VerifyData(data, signature, hash, RSASignaturePadding.Pkcs1);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    private static List<byte[]> ReadProtobufFields(ReadOnlySpan<byte> data, int wanted)
    {
        var results = new List<byte[]>();
        var offset = 0;
        while (offset < data.Length)
        {
            if (!TryReadVarint(data, ref offset, out var tag)) break;
            var wire = (int)(tag & 7);
            var number = (int)(tag >> 3);
            if (wire == 0)
            {
                if (!TryReadVarint(data, ref offset, out _)) break;
                continue;
            }
            if (wire != 2 || !TryReadVarint(data, ref offset, out var length)) break;
            var size = (int)length;
            if (size < 0 || offset + size > data.Length) break;
            if (number == wanted) results.Add(data.Slice(offset, size).ToArray());
            offset += size;
        }
        return results;
    }

    private static byte[]? ReadProtobufField(ReadOnlySpan<byte> data, int wanted)
    {
        var offset = 0;
        while (offset < data.Length)
        {
            if (!TryReadVarint(data, ref offset, out var tag)) return null;
            var wire = (int)(tag & 7);
            var number = (int)(tag >> 3);
            if (wire == 0)
            {
                if (!TryReadVarint(data, ref offset, out _)) return null;
                continue;
            }
            if (wire != 2 || !TryReadVarint(data, ref offset, out var length)) return null;
            var size = (int)length;
            if (size < 0 || offset + size > data.Length) return null;
            if (number == wanted) return data.Slice(offset, size).ToArray();
            offset += size;
        }
        return null;
    }

    private static bool TryReadVarint(ReadOnlySpan<byte> data, ref int offset, out ulong value)
    {
        value = 0;
        var shift = 0;
        while (offset < data.Length && shift < 64)
        {
            var current = data[offset++];
            value |= (ulong)(current & 0x7F) << shift;
            if ((current & 0x80) == 0) return true;
            shift += 7;
        }
        return false;
    }

    private static string ComputeExtensionId(byte[] publicKey)
    {
        var hash = SHA256.HashData(publicKey);
        var builder = new StringBuilder(32);
        for (var i = 0; i < 16; i++)
        {
            builder.Append((char)('a' + (hash[i] >> 4)));
            builder.Append((char)('a' + (hash[i] & 0xF)));
        }
        return builder.ToString();
    }

    // Without the key WebView2 derives an id from the folder path, so links such as
    // chrome-extension://<store id>/options.html stop matching what the store published.
    private static void InjectManifestKey(string folder, byte[] publicKey, string expectedId)
    {
        if (!string.Equals(ComputeExtensionId(publicKey), expectedId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }
        try
        {
            var path = Path.Combine(folder, "manifest.json");
            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject manifest ||
                manifest.ContainsKey("key"))
            {
                return;
            }
            manifest["key"] = Convert.ToBase64String(publicKey);
            File.WriteAllText(path, manifest.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A manifest that cannot be rewritten still loads, just with a path-derived id.
        }
    }

    [GeneratedRegex("[a-p]{32}")]
    private static partial Regex ExtensionIdRegex();
}

using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using VelarBrowser.Storage;
using Windows.Security.Credentials.UI;

namespace VelarBrowser.Services;

public sealed class SavedPassword
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Host { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public DateTime SavedAt { get; set; } = DateTime.Now;

    public string DisplayHost => Host.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
        ? Host[4..]
        : Host;

    public string Initial
    {
        get
        {
            foreach (var ch in DisplayHost)
            {
                if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
            }
            return "•";
        }
    }

    public string MaskedPassword => new('•', Math.Clamp(Password.Length, 6, 14));
}

// Credentials stay on this machine: the vault file is encrypted with the Windows user's DPAPI
// key, and revealing a password requires a fresh Windows Hello / PIN confirmation.
public sealed class PasswordVaultService
{
    private static readonly SemaphoreSlim VerificationGate = new(1, 1);

    private readonly string _path;
    private readonly object _gate = new();
    private List<SavedPassword> _entries = new();

    public PasswordVaultService(string? path = null)
    {
        _path = path ?? Path.Combine(AppPaths.Root, "passwords.dat");
        Load();
    }

    public IReadOnlyList<SavedPassword> Entries
    {
        get
        {
            lock (_gate) return _entries.ToList();
        }
    }

    public int Count
    {
        get
        {
            lock (_gate) return _entries.Count;
        }
    }

    public string FilePath => _path;

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var encrypted = File.ReadAllBytes(_path);
            if (encrypted.Length == 0) return;
            var plain = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            var loaded = JsonSerializer.Deserialize<List<SavedPassword>>(plain) ?? new List<SavedPassword>();
            lock (_gate) _entries = loaded.Where(e => !string.IsNullOrWhiteSpace(e.Host)).ToList();
        }
        catch (Exception ex) when (ex is IOException or CryptographicException or JsonException
                                       or UnauthorizedAccessException or NotSupportedException)
        {
            CrashLog.Write("Cofre de senhas", ex);
            lock (_gate) _entries = new List<SavedPassword>();
        }
    }

    private void Persist()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(_path)!);
                var json = JsonSerializer.SerializeToUtf8Bytes(_entries);
                var encrypted = ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser);
                var temp = _path + ".tmp";
                File.WriteAllBytes(temp, encrypted);
                File.Move(temp, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or UnauthorizedAccessException)
            {
                CrashLog.Write("Gravação do cofre de senhas", ex);
            }
        }
    }

    public SavedPassword? FindForHost(string host)
    {
        var normalized = NormalizeHost(host);
        if (normalized.Length == 0) return null;
        lock (_gate)
        {
            var exact = _entries.FirstOrDefault(e =>
                string.Equals(NormalizeHost(e.Host), normalized, StringComparison.OrdinalIgnoreCase));
            if (exact != null) return exact;
            // A credential saved for example.com serves its subdomains, but a credential
            // saved for a subdomain never leaks upward to the parent site.
            return _entries
                .Where(e =>
                {
                    var saved = NormalizeHost(e.Host);
                    return normalized.EndsWith("." + saved, StringComparison.OrdinalIgnoreCase);
                })
                .OrderByDescending(e => e.Host.Length)
                .FirstOrDefault();
        }
    }

    public SavedPassword Set(string host, string username, string password)
    {
        var normalized = NormalizeHost(host);
        lock (_gate)
        {
            var existing = _entries.FirstOrDefault(e =>
                string.Equals(NormalizeHost(e.Host), normalized, StringComparison.OrdinalIgnoreCase)
                && string.Equals(e.Username, username, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                existing.Username = username;
                existing.Password = password;
                existing.SavedAt = DateTime.Now;
                Persist();
                return existing;
            }
            var entry = new SavedPassword
            {
                Host = normalized,
                Username = username,
                Password = password
            };
            _entries.Insert(0, entry);
            Persist();
            return entry;
        }
    }

    public void Remove(Guid id)
    {
        lock (_gate) _entries.RemoveAll(e => e.Id == id);
        Persist();
    }

    public void Clear()
    {
        lock (_gate) _entries.Clear();
        Persist();
    }

    public void ClearSince(DateTime? cutoff)
    {
        lock (_gate)
        {
            if (cutoff is { } since) _entries.RemoveAll(e => e.SavedAt >= since);
            else _entries.Clear();
        }
        Persist();
    }

    public static string NormalizeHost(string? host)
    {
        var value = (host ?? "").Trim().ToLowerInvariant();
        if (value.Contains("://", StringComparison.Ordinal)
            && Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            value = uri.Host;
        }
        var colon = value.IndexOf(':');
        if (colon > 0) value = value[..colon];
        if (value.StartsWith("www.", StringComparison.Ordinal)) value = value[4..];
        return value.TrimEnd('.');
    }

    public static async Task<bool> VerifyWindowsUserAsync(string message)
    {
        if (!await VerificationGate.WaitAsync(TimeSpan.FromSeconds(2))) return false;
        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            if (availability != UserConsentVerifierAvailability.Available)
            {
                return false;
            }
            var result = await UserConsentVerifier.RequestVerificationAsync(message);
            return result == UserConsentVerificationResult.Verified;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            VerificationGate.Release();
        }
    }

    public static async Task<string?> HelloUnavailableReasonAsync()
    {
        try
        {
            var availability = await UserConsentVerifier.CheckAvailabilityAsync();
            return availability switch
            {
                UserConsentVerifierAvailability.Available => null,
                UserConsentVerifierAvailability.NotConfiguredForUser =>
                    "Configure um PIN ou o Windows Hello para ver as senhas salvas.",
                UserConsentVerifierAvailability.DeviceNotPresent =>
                    "Este computador não tem leitor biométrico nem PIN configurado.",
                UserConsentVerifierAvailability.DisabledByPolicy =>
                    "A verificação do Windows está desativada por política.",
                _ => "A verificação do Windows não está disponível agora."
            };
        }
        catch (Exception)
        {
            return "A verificação do Windows não está disponível agora.";
        }
    }
}

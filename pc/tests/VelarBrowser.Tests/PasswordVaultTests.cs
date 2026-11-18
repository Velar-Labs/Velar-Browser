using System.IO;
using VelarBrowser.Services;
using Xunit;

namespace VelarBrowser.Tests;

public class PasswordVaultTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "VelarTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Passwords_round_trip_encrypted_file()
    {
        var path = Path.Combine(_root, "passwords.dat");
        var first = new PasswordVaultService(path);
        first.Set("https://www.example.com/login", "ana@example.com", "s3nh4-forte");
        Assert.True(File.Exists(path));
        Assert.DoesNotContain("s3nh4", System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path)));

        var second = new PasswordVaultService(path);
        var entry = second.FindForHost("sub.example.com");
        Assert.NotNull(entry);
        Assert.Equal("ana@example.com", entry!.Username);
        Assert.Equal("s3nh4-forte", entry.Password);
        Assert.Equal("example.com", entry.DisplayHost);
    }

    [Fact]
    public void Subdomain_credential_does_not_match_parent_host()
    {
        var vault = new PasswordVaultService(Path.Combine(_root, "passwords.dat"));
        vault.Set("https://login.example.com/", "ana", "um");
        Assert.Null(vault.FindForHost("example.com"));
        Assert.NotNull(vault.FindForHost("login.example.com"));
        Assert.NotNull(vault.FindForHost("outro.login.example.com"));
    }

    [Fact]
    public void Set_updates_existing_username_and_clear_since_filters()
    {
        var vault = new PasswordVaultService(Path.Combine(_root, "passwords.dat"));
        vault.Set("example.com", "ana", "um");
        vault.Set("example.com", "ana", "dois");
        Assert.Equal(1, vault.Count);
        Assert.Equal("dois", vault.Entries[0].Password);

        vault.Set("outro.com", "bia", "tres");
        vault.ClearSince(DateTime.Now.AddDays(1));
        Assert.Equal(2, vault.Count);
        vault.ClearSince(DateTime.Now.AddDays(-1));
        Assert.Equal(0, vault.Count);
    }

    [Fact]
    public void Normalize_host_strips_scheme_www_port_and_path()
    {
        Assert.Equal("example.com", PasswordVaultService.NormalizeHost("https://www.example.com:8443/login"));
        Assert.Equal("example.com", PasswordVaultService.NormalizeHost("www.example.com."));
        Assert.Equal("", PasswordVaultService.NormalizeHost("  "));
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }
}

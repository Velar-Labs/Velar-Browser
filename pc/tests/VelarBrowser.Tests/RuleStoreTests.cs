using System.IO;
using VelarBrowser.Blocking;

namespace VelarBrowser.Tests;

public class RuleStoreTests
{
    private static RuleStore Fixture() =>
        RuleStore.Load(Path.Combine(AppContext.BaseDirectory, "fixture-pack"));

    [Fact]
    public void Loads_fixture_pack()
    {
        var store = Fixture();
        Assert.True(store.IsLoaded);
        Assert.Null(store.LoadError);
        Assert.Equal(2, store.HostCount);
        Assert.Equal(1, store.PatternCount);
    }

    [Fact]
    public void Missing_pack_is_reported()
    {
        var store = RuleStore.Load(Path.Combine(Path.GetTempPath(), "velar-pack-inexistente"));
        Assert.False(store.IsLoaded);
        Assert.False(string.IsNullOrWhiteSpace(store.LoadError));
    }

    [Theory]
    [InlineData("https://ads.example.com/banner.js", "script")]
    [InlineData("https://tracker.example.net/pixel.png", "image")]
    [InlineData("https://deep.tracker.example.net/x", "xmlhttprequest")]
    public void Blocks_hosts_and_subdomains(string url, string type)
    {
        var store = Fixture();
        Assert.True(store.IsBlocked(url, "example.com", type, true));
    }

    [Fact]
    public void Exception_host_is_allowed()
    {
        var store = Fixture();
        Assert.False(store.IsBlocked("https://good.example.com/ads.js", "example.com", "script", true));
    }

    [Fact]
    public void Pattern_only_matches_configured_path()
    {
        var store = Fixture();
        Assert.True(store.IsBlocked("https://example.com/path/ad.js", "example.com", "script", true));
        Assert.False(store.IsBlocked("https://example.com/path/content.js", "example.com", "script", true));
    }

    [Fact]
    public void Cosmetic_rules_are_exposed_per_domain()
    {
        var store = Fixture();
        Assert.Contains(".generic-ad", store.GenericCss);
        Assert.Contains(".ad-banner", store.DomainCss("www.example.com"));
        Assert.Equal("", store.DomainCss("outro.com"));
    }
}

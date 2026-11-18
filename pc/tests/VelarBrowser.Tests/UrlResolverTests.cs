using VelarBrowser.Core;

namespace VelarBrowser.Tests;

public class UrlResolverTests
{
    [Theory]
    [InlineData("example.com", "https://example.com/")]
    [InlineData("www.example.com/path?q=1", "https://www.example.com/path?q=1")]
    [InlineData("https://foo.dev/x", "https://foo.dev/x")]
    public void Resolve_adds_scheme_to_domains(string input, string expected)
    {
        Assert.Equal(expected, UrlResolver.Resolve(input).AbsoluteUri);
    }

    [Fact]
    public void Resolve_turns_plain_text_into_search()
    {
        var uri = UrlResolver.Resolve("gatos fofos");
        Assert.StartsWith("https://www.google.com/search", uri.AbsoluteUri);
        Assert.Contains("gatos%20fofos", uri.AbsoluteUri);
    }

    [Fact]
    public void Resolve_honors_custom_search_template()
    {
        var uri = UrlResolver.Resolve("privacidade", "https://duckduckgo.com/?q={0}");
        Assert.StartsWith("https://duckduckgo.com/", uri.AbsoluteUri);
        Assert.Contains("privacidade", uri.AbsoluteUri);
    }

    [Fact]
    public void UpgradeToHttps_changes_only_http()
    {
        Assert.Equal("https://example.com/", UrlResolver.UpgradeToHttps(new Uri("http://example.com")).AbsoluteUri);
        Assert.Equal("https://example.com/", UrlResolver.UpgradeToHttps(new Uri("https://example.com")).AbsoluteUri);
        Assert.Equal("http://127.0.0.1:8765/login",
            UrlResolver.UpgradeToHttps(new Uri("http://127.0.0.1:8765/login")).AbsoluteUri);
        Assert.Equal("http://localhost:8765/",
            UrlResolver.UpgradeToHttps(new Uri("http://localhost:8765/")).AbsoluteUri);
    }

    [Theory]
    [InlineData("https://www.example.com/a", "example.com")]
    [InlineData("https://sub.example.com/", "sub.example.com")]
    [InlineData("não é url", "")]
    public void HostKey_strips_www_and_ignores_invalid(string url, string expected)
    {
        Assert.Equal(expected, UrlResolver.HostKey(url));
    }

    [Theory]
    [InlineData("news.example.com", "example.com")]
    [InlineData("shop.example.co.uk", "example.co.uk")]
    [InlineData("localhost", "localhost")]
    public void BaseDomain_handles_two_level_suffixes(string host, string expected)
    {
        Assert.Equal(expected, UrlResolver.BaseDomain(host));
    }

    [Fact]
    public void Third_party_uses_base_domain()
    {
        Assert.False(UrlResolver.IsThirdParty("ads.example.com", "www.example.com"));
        Assert.True(UrlResolver.IsThirdParty("tracker.other.net", "example.com"));
        Assert.False(UrlResolver.IsThirdParty("cdn.example.co.uk", "shop.example.co.uk"));
    }
}

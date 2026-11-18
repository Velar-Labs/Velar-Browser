using VelarBrowser.Services;
using Xunit;

namespace VelarBrowser.Tests;

public class TranslateServiceTests
{
    [Fact]
    public void Builds_google_translate_proxy_for_http_urls()
    {
        var translated = TranslateService.ToPortuguese("https://edition.cnn.com/world?x=1");
        Assert.NotNull(translated);
        Assert.StartsWith("https://edition-cnn-com.translate.goog/world", translated);
        Assert.Contains("_x_tr_sl=auto", translated);
        Assert.Contains("_x_tr_tl=pt", translated);
        Assert.Contains("x=1", translated);
    }

    [Fact]
    public void Ignores_already_translated_pages_and_other_schemes()
    {
        Assert.Null(TranslateService.ToPortuguese("https://edition-cnn-com.translate.goog/world"));
        Assert.Null(TranslateService.ToPortuguese("https://velar.local/newtab.html"));
        Assert.Null(TranslateService.ToPortuguese("about:blank"));
        Assert.Null(TranslateService.ToPortuguese("not a url"));
    }

    [Fact]
    public void Builds_proxy_for_the_requested_target_language()
    {
        var spanish = TranslateService.ToLanguage("https://edition.cnn.com/world", "es");
        Assert.NotNull(spanish);
        Assert.Contains("_x_tr_tl=es", spanish);
        var chinese = TranslateService.ToLanguage("https://edition.cnn.com/world", "zh-CN");
        Assert.NotNull(chinese);
        Assert.Contains("_x_tr_tl=zh-CN", chinese);
    }

    [Fact]
    public void Proxy_is_not_built_twice_for_translated_hosts()
    {
        Assert.Null(TranslateService.ToLanguage("https://edition-cnn-com.translate.goog/world", "en"));
    }
}

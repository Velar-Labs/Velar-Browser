using VelarBrowser.Services;
using Xunit;

namespace VelarBrowser.Tests;

public class TranslateServiceTests
{
    [Fact]
    public void Supports_public_http_pages_only()
    {
        Assert.True(TranslateService.Supports("https://edition.cnn.com/world?x=1"));
        Assert.True(TranslateService.Supports("http://example.org/page"));
        Assert.False(TranslateService.Supports("https://velar.local/newtab.html"));
        Assert.False(TranslateService.Supports("about:blank"));
        Assert.False(TranslateService.Supports("not a url"));
        Assert.False(TranslateService.Supports("https://localhost:8080/"));
        Assert.False(TranslateService.Supports("https://edition-cnn-com.translate.goog/world"));
    }

    [Fact]
    public void Parses_auto_source_pairs()
    {
        var parsed = TranslateService.ParseResponse("[['Olá mundo','en'],['Bom dia','en']]".Replace('\'', '"'));
        Assert.NotNull(parsed);
        Assert.Equal(new[] { "Olá mundo", "Bom dia" }, parsed);
    }

    [Fact]
    public void Parses_plain_string_list()
    {
        var parsed = TranslateService.ParseResponse("[\"Olá mundo\",\"Bom dia\"]");
        Assert.NotNull(parsed);
        Assert.Equal(new[] { "Olá mundo", "Bom dia" }, parsed);
    }

    [Fact]
    public void Rejects_html_error_pages()
    {
        Assert.Null(TranslateService.ParseResponse("<html>unusual traffic</html>"));
        Assert.Null(TranslateService.ParseResponse("[{\"bad\":true}]"));
    }

    [Fact]
    public void Batch_plan_keeps_every_text_in_order()
    {
        var texts = new List<string>();
        for (var i = 0; i < 95; i++) texts.Add(new string('a', 100));
        var batches = TranslateService.PlanBatches(texts);
        Assert.Equal(95, batches.Sum(b => b.Length));
        Assert.Equal(0, batches[0].Start);
        for (var i = 1; i < batches.Count; i++)
        {
            Assert.Equal(batches[i - 1].Start + batches[i - 1].Length, batches[i].Start);
        }
        Assert.All(batches, b => Assert.InRange(b.Length, 1, 40));
    }

    [Fact]
    public void Batch_plan_splits_on_character_budget()
    {
        var texts = new List<string> { new('a', 4000), new('b', 4000) };
        var batches = TranslateService.PlanBatches(texts);
        Assert.Equal(2, batches.Count);
        Assert.Equal((0, 1), batches[0]);
        Assert.Equal((1, 1), batches[1]);
    }
}

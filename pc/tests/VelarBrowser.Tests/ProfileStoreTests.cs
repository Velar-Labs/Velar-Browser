using System.IO;
using VelarBrowser.Models;
using VelarBrowser.Storage;

namespace VelarBrowser.Tests;

public class ProfileStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(), "VelarTests", Guid.NewGuid().ToString("N"));

    [Fact]
    public void Settings_bookmarks_history_and_site_rules_round_trip()
    {
        var first = ProfileStore.Create(_root);
        first.Settings.Theme = ThemeMode.Dark;
        first.Settings.SearchEngine = "DuckDuckGo";
        first.Settings.HibernateMinutes = 30;
        first.AddBookmark("https://example.com", "Example");
        first.AddHistory("https://example.com", "Example");
        first.SetShield("example.com", false);
        first.Save();

        var second = ProfileStore.Create(_root);
        Assert.Equal(ThemeMode.Dark, second.Settings.Theme);
        Assert.Equal("DuckDuckGo", second.Settings.SearchEngine);
        Assert.Equal(30, second.Settings.HibernateMinutes);
        Assert.True(second.IsBookmarked("https://example.com"));
        Assert.False(second.IsShieldEnabled("example.com"));
        Assert.True(second.IsShieldEnabled("outro.com"));
        Assert.Single(second.History);
    }

    [Fact]
    public void History_supports_remove_and_clear()
    {
        var store = ProfileStore.Create(_root);
        store.AddHistory("https://a.com", "A");
        store.AddHistory("https://b.com", "B");
        var id = store.History.First(h => h.Url == "https://a.com").Id;
        store.RemoveHistory(id);
        Assert.DoesNotContain(store.History, h => h.Url == "https://a.com");
        store.ClearHistory();
        Assert.Empty(store.History);
    }

    [Fact]
    public void Bookmarks_do_not_duplicate()
    {
        var store = ProfileStore.Create(_root);
        store.AddBookmark("https://example.com", "Primeiro");
        store.AddBookmark("https://example.com", "Segundo");
        Assert.Single(store.Bookmarks);
        Assert.Equal("Segundo", store.Bookmarks[0].Title);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, true); } catch { }
    }
}

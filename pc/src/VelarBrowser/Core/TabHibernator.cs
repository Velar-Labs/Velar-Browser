namespace VelarBrowser.Core;

public static class TabHibernator
{
    public static IReadOnlyList<BrowserTab> FindIdle(
        IEnumerable<BrowserTab> tabs, BrowserTab? active, int minutes, DateTime utcNow)
    {
        var limit = Math.Max(1, minutes);
        var cutoff = utcNow.AddMinutes(-limit);
        return tabs
            .Where(t => !ReferenceEquals(t, active))
            .Where(t => t.WebView != null && !t.IsHibernated && !t.IsLoading)
            .Where(t => t.LastAccess <= cutoff)
            .ToList();
    }
}

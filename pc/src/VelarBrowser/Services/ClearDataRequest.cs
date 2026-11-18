using Microsoft.Web.WebView2.Core;

namespace VelarBrowser.Services;

[Flags]
public enum ClearDataKinds
{
    None = 0,
    History = 1,
    Downloads = 2,
    Cookies = 4,
    Cache = 8,
    Passwords = 16,
    SiteSettings = 32
}

public enum ClearDataRange
{
    Last15Minutes,
    LastHour,
    LastDay,
    LastWeek,
    LastFourWeeks,
    AllTime
}

public sealed class ClearDataRequest
{
    public ClearDataKinds Kinds { get; init; }
    public DateTime? Start { get; init; }
    public DateTime End { get; init; } = DateTime.Now;

    public bool Has(ClearDataKinds kind) => (Kinds & kind) != 0;

    public CoreWebView2BrowsingDataKinds ToWebViewKinds()
    {
        var kinds = default(CoreWebView2BrowsingDataKinds);
        if (Has(ClearDataKinds.History)) kinds |= CoreWebView2BrowsingDataKinds.BrowsingHistory;
        if (Has(ClearDataKinds.Downloads)) kinds |= CoreWebView2BrowsingDataKinds.DownloadHistory;
        if (Has(ClearDataKinds.Cookies))
        {
            // IndexedDB and FileSystems must follow the cookies, otherwise sites that keep
            // their login inside IndexedDB (WhatsApp Web) stay half logged in and hang on load.
            kinds |= CoreWebView2BrowsingDataKinds.Cookies
                     | CoreWebView2BrowsingDataKinds.AllDomStorage
                     | CoreWebView2BrowsingDataKinds.ServiceWorkers
                     | CoreWebView2BrowsingDataKinds.IndexedDb
                     | CoreWebView2BrowsingDataKinds.FileSystems;
        }
        if (Has(ClearDataKinds.Cache))
        {
            kinds |= CoreWebView2BrowsingDataKinds.DiskCache
                     | CoreWebView2BrowsingDataKinds.CacheStorage;
        }
        if (Has(ClearDataKinds.Passwords))
        {
            kinds |= CoreWebView2BrowsingDataKinds.GeneralAutofill
                     | CoreWebView2BrowsingDataKinds.PasswordAutosave;
        }
        if (Has(ClearDataKinds.SiteSettings)) kinds |= CoreWebView2BrowsingDataKinds.Settings;
        return kinds;
    }
}

public static class ClearDataRanges
{
    public static (DateTime? Start, DateTime End) Resolve(ClearDataRange range, DateTime now) => range switch
    {
        ClearDataRange.Last15Minutes => (now.AddMinutes(-15), now),
        ClearDataRange.LastHour => (now.AddHours(-1), now),
        ClearDataRange.LastDay => (now.AddDays(-1), now),
        ClearDataRange.LastWeek => (now.AddDays(-7), now),
        ClearDataRange.LastFourWeeks => (now.AddDays(-28), now),
        _ => (null, now)
    };
}

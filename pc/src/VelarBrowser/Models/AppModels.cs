using System.Text.Json.Serialization;

namespace VelarBrowser.Models;

public enum ThemeMode
{
    System,
    Light,
    Dark
}

public sealed class AppSettings
{
    public ThemeMode Theme { get; set; } = ThemeMode.System;
    public string SearchEngine { get; set; } = "Google";
    public bool ShieldEnabled { get; set; } = true;
    public bool HttpsOnly { get; set; } = true;
    public int HibernateMinutes { get; set; } = 15;
    public string StartupMode { get; set; } = "session";
    public List<string> StartupUrls { get; set; } = new();
    public bool SavePasswords { get; set; } = true;
    public bool VerticalTabs { get; set; } = true;
    public bool TabRailCollapsed { get; set; }
    public double TabRailWidth { get; set; } = 228;
    public bool CompactTabs { get; set; }
    public bool ShowBookmarksBar { get; set; } = true;
    public bool MiddleClickClosesTabs { get; set; } = true;
    public bool AlwaysHideTabClose { get; set; }
    public bool VerticalTabsRight { get; set; }
    public bool RailScrollbars { get; set; }
    public bool ShowHomeButton { get; set; } = true;
    public bool AutofillSuggestions { get; set; } = true;
    public string AccentColor { get; set; } = "green";
    public string NewTabBackground { get; set; } = "photo";
    public long TotalBlocked { get; set; }

    [JsonIgnore]
    public string SearchTemplate => SearchEngine switch
    {
        "DuckDuckGo" => "https://duckduckgo.com/?q={0}",
        "Bing" => "https://www.bing.com/search?q={0}",
        "Brave" => "https://search.brave.com/search?q={0}",
        _ => "https://www.google.com/search?q={0}"
    };
}

public sealed class HistoryEntry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime VisitedAt { get; set; } = DateTime.Now;
}

public sealed class Bookmark
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Url { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    [JsonIgnore]
    public string Initial
    {
        get
        {
            foreach (var ch in string.IsNullOrWhiteSpace(Title) ? Url : Title)
            {
                if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
            }
            return "•";
        }
    }
}

public sealed class SessionState
{
    public List<string> Urls { get; set; } = new();
    public int ActiveIndex { get; set; }
    public DateTime SavedAt { get; set; } = DateTime.Now;
}

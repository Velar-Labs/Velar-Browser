using System.IO;
using System.Text.Json.Serialization;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using VelarBrowser.Services;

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
    public ThemeMode SiteTheme { get; set; } = ThemeMode.Light;
    public string SearchEngine { get; set; } = "Google";
    public bool ShieldEnabled { get; set; } = true;
    public bool HttpsOnly { get; set; } = true;
    public int HibernateMinutes { get; set; } = 15;
    public string StartupMode { get; set; } = "newtab";
    public bool StartupModeMigrated { get; set; }
    public List<string> StartupUrls { get; set; } = new();
    public bool SavePasswords { get; set; } = true;
    public bool VerticalTabs { get; set; }
    public bool TabRailCollapsed { get; set; }
    public double TabRailWidth { get; set; } = 228;
    public bool CompactTabs { get; set; }
    public bool ShowBookmarksBar { get; set; } = true;
    public bool MiddleClickClosesTabs { get; set; } = true;
    public bool VerticalTabsRight { get; set; }
    public bool RailScrollbars { get; set; }
    public bool ShowHomeButton { get; set; } = true;
    public bool AutofillSuggestions { get; set; } = true;
    public int ZoomPercent { get; set; } = 100;
    public string TranslateTarget { get; set; } = "pt";
    public List<string> NeverTranslateSites { get; set; } = new();
    public List<string> NeverTranslateLangs { get; set; } = new();
    public string AccentColor { get; set; } = "green";
    public string NewTabBackground { get; set; } = "photo";
    public bool WindowBoundsSaved { get; set; }
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }
    public bool WindowMaximized { get; set; }
    public bool ClearOnExit { get; set; }
    public ClearDataKinds ClearOnExitKinds { get; set; } =
        ClearDataKinds.History | ClearDataKinds.Cookies | ClearDataKinds.Cache;
    public ClearDataRange ClearOnExitRange { get; set; } = ClearDataRange.AllTime;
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
    public string? IconFile { get; set; }

    private bool _iconLoaded;
    private ImageSource? _icon;

    [JsonIgnore]
    public ImageSource? Icon
    {
        get
        {
            if (_iconLoaded) return _icon;
            _iconLoaded = true;
            if (string.IsNullOrWhiteSpace(IconFile) || !File.Exists(IconFile)) return _icon;
            try
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.UriSource = new Uri(IconFile);
                image.EndInit();
                image.Freeze();
                _icon = image;
            }
            catch (Exception ex) when (ex is IOException or NotSupportedException or UriFormatException)
            {
                // A missing icon falls back to the letter tile.
            }
            return _icon;
        }
    }

    [JsonIgnore]
    public bool HasIcon => Icon is not null;

    public void ResetIconCache()
    {
        _iconLoaded = false;
        _icon = null;
    }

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

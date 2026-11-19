using System.IO;
using VelarBrowser.Models;

namespace VelarBrowser.Storage;

public sealed class ProfileStore
{
    private const int HistoryCap = 5000;
    private readonly string _root;
    private readonly object _gate = new();
    private System.Threading.Timer? _historySaveTimer;

    public AppSettings Settings { get; private set; } = new();
    public List<HistoryEntry> History { get; } = new();
    public List<Bookmark> Bookmarks { get; } = new();
    public Dictionary<string, bool> SiteSettings { get; } = new(StringComparer.OrdinalIgnoreCase);
    public SessionState LastSession { get; private set; } = new();

    private ProfileStore(string root) => _root = root;

    public static ProfileStore Create(string? root = null)
    {
        var store = new ProfileStore(root ?? AppPaths.Root);
        store.Load();
        return store;
    }

    private void Load()
    {
        Settings = JsonStore.Load(Path.Combine(_root, "settings.json"), () => new AppSettings());
        if (!Settings.StartupModeMigrated)
        {
            // Session restore used to be the default; profiles that never picked a mode
            // should start on the new tab page instead of reopening old sites.
            if (Settings.StartupMode == "session") Settings.StartupMode = "newtab";
            Settings.StartupModeMigrated = true;
        }
        var history = JsonStore.Load(Path.Combine(_root, "history.json"), () => new List<HistoryEntry>());
        History.AddRange(history.OrderByDescending(h => h.VisitedAt).Take(HistoryCap));
        Bookmarks.AddRange(JsonStore.Load(Path.Combine(_root, "bookmarks.json"), () => new List<Bookmark>()));
        foreach (var pair in JsonStore.Load(Path.Combine(_root, "site_settings.json"),
                     () => new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase)))
        {
            SiteSettings[pair.Key] = pair.Value;
        }
        LastSession = JsonStore.Load(Path.Combine(_root, "session.json"), () => new SessionState());
    }

    public void Save()
    {
        lock (_gate)
        {
            JsonStore.Save(Path.Combine(_root, "settings.json"), Settings);
            JsonStore.Save(Path.Combine(_root, "history.json"), History);
            JsonStore.Save(Path.Combine(_root, "bookmarks.json"), Bookmarks);
            JsonStore.Save(Path.Combine(_root, "site_settings.json"), SiteSettings);
            JsonStore.Save(Path.Combine(_root, "session.json"), LastSession);
        }
    }

    public void SaveSession(IEnumerable<string> urls, int activeIndex)
    {
        lock (_gate)
        {
            LastSession = new SessionState
            {
                Urls = urls.ToList(),
                ActiveIndex = Math.Max(0, activeIndex),
                SavedAt = DateTime.Now
            };
            JsonStore.Save(Path.Combine(_root, "session.json"), LastSession);
        }
    }

    public void AddHistory(string url, string title)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        lock (_gate)
        {
            History.Insert(0, new HistoryEntry { Url = url, Title = title });
            if (History.Count > HistoryCap) History.RemoveRange(HistoryCap, History.Count - HistoryCap);
        }
        // Navigation no longer waits for a full JSON rewrite; the window close path flushes it.
        ScheduleHistorySave();
    }

    private void ScheduleHistorySave()
    {
        _historySaveTimer?.Dispose();
        _historySaveTimer = new System.Threading.Timer(_ =>
        {
            try { Save(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }, null, 1500, Timeout.Infinite);
    }

    public void Flush()
    {
        _historySaveTimer?.Dispose();
        _historySaveTimer = null;
        Save();
    }

    public void ClearHistory(DateTime? since = null)
    {
        lock (_gate)
        {
            if (since is { } cutoff) History.RemoveAll(h => h.VisitedAt >= cutoff);
            else History.Clear();
        }
        Save();
    }

    public void RemoveHistory(Guid id)
    {
        lock (_gate) History.RemoveAll(h => h.Id == id);
        Save();
    }

    public Bookmark AddBookmark(string url, string title)
    {
        lock (_gate)
        {
            var existing = Bookmarks.FirstOrDefault(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase));
            if (existing != null)
            {
                existing.Title = title;
                Save();
                return existing;
            }
            var bookmark = new Bookmark { Url = url, Title = title };
            Bookmarks.Insert(0, bookmark);
            Save();
            return bookmark;
        }
    }

    public bool AddBookmarkIfMissing(string url, string title)
    {
        lock (_gate)
        {
            if (Bookmarks.Any(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase))) return false;
            Bookmarks.Insert(0, new Bookmark { Url = url, Title = title });
            return true;
        }
    }

    public void RemoveBookmark(Guid id)
    {
        lock (_gate) Bookmarks.RemoveAll(b => b.Id == id);
        Save();
    }

    public void ClearBookmarks()
    {
        lock (_gate) Bookmarks.Clear();
        Save();
    }

    public bool IsBookmarked(string url) =>
        Bookmarks.Any(b => string.Equals(b.Url, url, StringComparison.OrdinalIgnoreCase));

    public bool IsShieldEnabled(string host)
    {
        if (string.IsNullOrEmpty(host)) return Settings.ShieldEnabled;
        return SiteSettings.TryGetValue(host, out var enabled) ? enabled : Settings.ShieldEnabled;
    }

    public void SetShield(string host, bool enabled)
    {
        if (string.IsNullOrEmpty(host)) return;
        SiteSettings[host] = enabled;
        Save();
    }

    public void IncrementBlocked(string host)
    {
        Settings.TotalBlocked++;
    }
}
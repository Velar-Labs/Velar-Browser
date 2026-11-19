using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Wpf;

namespace VelarBrowser.Core;

public sealed class BrowserTab : INotifyPropertyChanged
{
    private string? _url;
    private string _title = "Nova aba";
    private bool _isLoading;
    private bool _isActive;
    private bool _isHibernated;
    private int _blockedCount;
    private BitmapSource? _favicon;
    private DateTime _lastAccess = DateTime.UtcNow;

    public Guid Id { get; } = Guid.NewGuid();
    public bool IsPrivate { get; init; }
    public WebView2? WebView { get; set; }

    public string? Url
    {
        get => _url;
        set
        {
            if (Set(ref _url, value))
            {
                OnPropertyChanged(nameof(HostKey));
                OnPropertyChanged(nameof(DisplayUrl));
            }
        }
    }

    public string Title
    {
        get => _title;
        set
        {
            if (Set(ref _title, value))
            {
                OnPropertyChanged(nameof(DisplayTitle));
                OnPropertyChanged(nameof(Initial));
            }
        }
    }

    public bool IsLoading
    {
        get => _isLoading;
        set => Set(ref _isLoading, value);
    }

    public bool IsActive
    {
        get => _isActive;
        set => Set(ref _isActive, value);
    }

    public bool IsHibernated
    {
        get => _isHibernated;
        set => Set(ref _isHibernated, value);
    }

    public int BlockedCount
    {
        get => _blockedCount;
        set => Set(ref _blockedCount, value);
    }

    // Transient aborts (redirects, connection resets) are retried before an error page appears.
    public int NavFailures { get; set; }
    // Set right before our own retry navigation; that navigation must not reset the budget,
    // otherwise every automatic retry looks user-initiated and the retry chain never ends.
    public bool AutoRetry { get; set; }

    // Language declared by the current document, used by the translate offer bar.
    public string? DetectedLang { get; set; }
    public bool TranslateDismissed { get; set; }
    // Set while the in-place translation is applied, cleared by restore or navigation.
    public string? TranslatedTo { get; set; }
    // Unreadable from page scripts: it only exists inside the injected closure.
    public string TranslateToken { get; } = Guid.NewGuid().ToString("N");

    public BitmapSource? Favicon
    {
        get => _favicon;
        set
        {
            if (Set(ref _favicon, value)) OnPropertyChanged(nameof(HasFavicon));
        }
    }

    public DateTime LastAccess
    {
        get => _lastAccess;
        set
        {
            _lastAccess = value;
            OnPropertyChanged();
        }
    }

    public string HostKey => UrlResolver.HostKey(Url);
    public string DisplayTitle => string.IsNullOrWhiteSpace(Title) ? HostKey : Title;
    public string Initial
    {
        get
        {
            foreach (var ch in DisplayTitle)
            {
                if (char.IsLetterOrDigit(ch)) return char.ToUpperInvariant(ch).ToString();
            }
            return "•";
        }
    }
    public string DisplayUrl => Url ?? "";
    public bool HasFavicon => Favicon != null;

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

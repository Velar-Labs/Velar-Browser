using System.Collections.ObjectModel;

namespace VelarBrowser.Core;

public sealed class TabManager
{
    public ObservableCollection<BrowserTab> Tabs { get; } = new();
    public BrowserTab? Active { get; private set; }

    public event EventHandler<BrowserTab?>? ActiveChanged;
    public event EventHandler? TabsChanged;

    public BrowserTab Create(string? url, bool isPrivate = false)
    {
        var tab = new BrowserTab { Url = url, IsPrivate = isPrivate };
        Tabs.Add(tab);
        TabsChanged?.Invoke(this, EventArgs.Empty);
        Select(tab);
        return tab;
    }

    public void Select(BrowserTab? tab)
    {
        if (tab != null && !Tabs.Contains(tab)) return;
        if (ReferenceEquals(tab, Active)) return;
        if (Active != null) Active.IsActive = false;
        Active = tab;
        if (Active != null)
        {
            Active.IsActive = true;
            Active.LastAccess = DateTime.UtcNow;
        }
        ActiveChanged?.Invoke(this, Active);
    }

    public void Close(BrowserTab tab)
    {
        var index = Tabs.IndexOf(tab);
        if (index < 0) return;
        Tabs.RemoveAt(index);
        TabsChanged?.Invoke(this, EventArgs.Empty);
        tab.WebView?.Dispose();
        tab.WebView = null;
        if (ReferenceEquals(tab, Active))
        {
            var next = Tabs.Count == 0 ? null : Tabs[Math.Min(index, Tabs.Count - 1)];
            Active = null;
            Select(next);
        }
    }

    public BrowserTab? FindByWebView(object? sender)
    {
        return Tabs.FirstOrDefault(t => ReferenceEquals(t.WebView?.CoreWebView2, sender));
    }
}

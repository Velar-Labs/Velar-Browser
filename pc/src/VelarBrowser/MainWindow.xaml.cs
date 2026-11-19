using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VelarBrowser.Blocking;
using VelarBrowser.Core;
using VelarBrowser.Models;
using VelarBrowser.Services;
using VelarBrowser.Storage;
using VelarBrowser.Views;

namespace VelarBrowser;

public partial class MainWindow : Window
{
    private const string NewTabUrl = "https://velar.local/newtab.html";

    private const string PasswordScript =
        // Only the main document may offer a credential: a password field inside an ad or
        // third-party frame would otherwise be attributed to the site in the address bar.
        "(function(){if(window.__velarCred)return;if(window.top!==window)return;window.__velarCred=true;" +
        "window.addEventListener('submit',function(e){try{" +
        "if(e.defaultPrevented)return;" +
        "var f=e.target;if(!f||!f.querySelector)return;" +
        "var p=f.querySelector('input[type=password]');if(!p||!p.value)return;" +
        "var u='';var list=f.querySelectorAll('input');" +
        "for(var i=0;i<list.length;i++){var el=list[i];if(el===p)break;" +
        "var t=(el.type||'text').toLowerCase();if(t==='text'||t==='email'||t==='tel')u=el.value;}" +
        "if(!u)return;" +
        "e.preventDefault();" +
        "chrome.webview.postMessage({type:'velar-credential-offer',username:u,password:p.value});" +
        "setTimeout(function(){try{HTMLFormElement.prototype.submit.call(f);}catch(err){}},150);" +
        "}catch(err){}},false);" +
        "window.__velarFill=function(u,p){try{" +
        "var pw=document.querySelector('input[type=password]');if(!pw)return;" +
        "var scope=pw.form||document;var list=scope.querySelectorAll('input');var prev=null;" +
        "for(var i=0;i<list.length;i++){var el=list[i];if(el===pw)break;" +
        "var t=(el.type||'text').toLowerCase();if(t==='text'||t==='email'||t==='tel')prev=el;}" +
        "if(prev&&u){prev.value=u;prev.dispatchEvent(new Event('input',{bubbles:true}));}" +
        "pw.value=p;pw.dispatchEvent(new Event('input',{bubbles:true}));" +
        "}catch(err){}};" +
        "})();";

    // The popup is offered once per document, after load, using the page's declared language.
    private const string LanguageScript =
        "(function(){if(window.__velarLang)return;window.__velarLang=true;" +
        "var sent=false;function detect(){try{if(sent)return;" +
        "var l=((document.documentElement&&document.documentElement.lang)||'').toLowerCase();" +
        "if(!l)return;sent=true;" +
        "chrome.webview.postMessage({type:'velar-lang',lang:l.slice(0,12)});" +
        "}catch(e){}}" +
        "if(document.readyState==='complete')detect();else window.addEventListener('load',detect);" +
        "})();";

    private readonly ProfileStore _profile;
    private readonly PasswordVaultService _passwords;
    private readonly RuleStore _rules;
    private readonly ThemeService _theme;
    private readonly TabManager _tabs = new();
    private readonly DownloadManager _downloads = new();
    private readonly ShieldService _shields;
    private readonly CosmeticInjector _cosmetics;
    private readonly ExtensionService _extensions = new();
    private readonly ObservableCollection<InstalledExtension> _extensionBadges = new();
    private readonly ObservableCollection<InstalledExtension> _extensionPanelItems = new();
    private readonly DispatcherTimer _memoryTimer;
    private readonly DispatcherTimer _hibernateTimer;
    private readonly SettingsSection? _startupSection;
    private readonly string? _initialUrl;
    private readonly bool _initialPrivate;
    private readonly CoreWebView2Environment? _sharedEnvironment;
    private readonly bool _isPrimaryWindow;
    private static int _openWindows;
    private BrowserTab? _tearTab;
    private Point _tearOrigin;
    private bool _tearArmed;
    private bool _tearDragging;
    private BrowserTab? _splitTab;
    private BrowserTab? _splitPrimary;
    private bool _windowCounted;
    private string _historyFilter = "";
    private string _bookmarkFilter = "";
    private CoreWebView2Environment? _publicEnv;
    private PrivateEnvironment? _privateEnv;
    private bool _closing;
    private bool _clearOnExitDone;
    private bool _googleSignedIn;
    private int _blockedUpdatePending;
    private PendingCredential? _pendingCredential;

    private sealed record PendingCredential(string Host, string Username, string Password);

    private enum PanelKind
    {
        History,
        Bookmarks,
        Downloads
    }

    public static readonly DependencyProperty RailCompactProperty = DependencyProperty.Register(
        nameof(RailCompact), typeof(bool), typeof(MainWindow), new PropertyMetadata(false));

    public bool RailCompact
    {
        get => (bool)GetValue(RailCompactProperty);
        set => SetValue(RailCompactProperty, value);
    }

    public MainWindow(ProfileStore profile, RuleStore rules, ThemeService theme,
        SettingsSection? startupSection = null, string? initialUrl = null,
        CoreWebView2Environment? sharedEnvironment = null, bool initialPrivate = false)
    {
        InitializeComponent();
        _profile = profile;
        _passwords = new PasswordVaultService();
        _rules = rules;
        _theme = theme;
        _startupSection = startupSection;
        _initialUrl = initialUrl;
        _initialPrivate = initialPrivate;
        _sharedEnvironment = sharedEnvironment;
        // A window created by tearing a tab off shares the profile, rules and theme but must
        // not overwrite the main window's saved bounds or session when it closes.
        _isPrimaryWindow = initialUrl is null && sharedEnvironment is null;
        Interlocked.Increment(ref _openWindows);
        _shields = new ShieldService(rules, profile, OnBlocked);
        _cosmetics = new CosmeticInjector(rules);

        TabStrip.ItemsSource = _tabs.Tabs;
        TabRailList.ItemsSource = _tabs.Tabs;
        ExtensionBar.ItemsSource = _extensionBadges;
        ExtensionsPanelList.ItemsSource = _extensionPanelItems;
        _extensions.Changed += (_, _) =>
            Dispatcher.BeginInvoke(new Action(() => _ = RefreshExtensionBadgesAsync()));
        _tabs.ActiveChanged += (_, tab) => OnActiveChanged(tab);
        _tabs.TabsChanged += (_, _) => OnTabsChanged();
        _downloads.Changed += (_, _) => { if (DownloadsPanel.Visibility == Visibility.Visible) DownloadsList.Items.Refresh(); };
        _theme.Changed += (_, _) => PushNewTabConfig();
        LoadLogo();
        ApplyTabLayout();
        ApplyBookmarksBar();
        RestoreWindowBounds();
        // A borderless WindowChrome window maximizes to the whole monitor, which puts the
        // status bar and the new-tab dock behind the taskbar. Clamp the maximized rect to
        // the monitor work area instead.
        SourceInitialized += (_, _) =>
        {
            _hwndSource = PresentationSource.FromVisual(this) as HwndSource;
            _hwndSource?.AddHook(MaximizeWorkAreaProc);
        };
        Closed += (_, _) => _hwndSource?.RemoveHook(MaximizeWorkAreaProc);
        PreviewMouseMove += Window_PreviewMouseMove;
        PreviewMouseLeftButtonUp += Window_PreviewMouseLeftButtonUp;
        LostMouseCapture += (_, _) => { _tearArmed = false; _tearDragging = false; };

        HistoryList.ItemsSource = _profile.History;
        BookmarksList.ItemsSource = _profile.Bookmarks;
        BookmarksBarList.ItemsSource = _profile.Bookmarks;
        DownloadsList.ItemsSource = _downloads.Items;
        if (CollectionViewSource.GetDefaultView(_profile.History) is { } historyView)
        {
            historyView.Filter = o => Matches(o as HistoryEntry, _historyFilter, h => h.Title, h => h.Url);
        }
        if (CollectionViewSource.GetDefaultView(_profile.Bookmarks) is { } bookmarkView)
        {
            bookmarkView.Filter = o => Matches(o as Bookmark, _bookmarkFilter, b => b.Title, b => b.Url);
        }

        _memoryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _memoryTimer.Tick += (_, _) => UpdateStats();
        _hibernateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(45) };
        _hibernateTimer.Tick += (_, _) => HibernateIdleTabs();

        Loaded += MainWindow_Loaded;
        _memoryTimer.Start();
        _hibernateTimer.Start();
        UpdateStats();
        // Creating the WebView2 environment takes a few seconds on first use; start it now so
        // the first tab does not sit on a blank window while the runtime boots.
        _ = PrewarmEnvironmentAsync();
        FilterText.Text = _rules.IsLoaded ? $"Filtros: {FormatVersion(_rules.Version)}" : "Filtros: indisponíveis";
        if (!_rules.IsLoaded)
        {
            StatusText.Text = "Aviso: " + (_rules.LoadError ?? "pacote de filtros ausente.");
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        var restored = 0;
        var custom = false;
        if (_initialUrl is { Length: > 0 } initial)
        {
            // A window opened by dragging a tab out lives on its own URL only.
            await NewTabAsync(initial, _initialPrivate);
        }
        else if (_startupSection is null)
        {
            if (_profile.Settings.StartupMode == "session")
            {
                var urls = _profile.LastSession.Urls.Where(IsRestorable).Take(20).ToList();
                foreach (var url in urls)
                {
                    await NewTabAsync(url, false);
                    restored++;
                }
                if (restored > 0)
                {
                    var index = Math.Clamp(_profile.LastSession.ActiveIndex, 0, _tabs.Tabs.Count - 1);
                    _tabs.Select(_tabs.Tabs[index]);
                }
            }
            else if (_profile.Settings.StartupMode == "custom")
            {
                foreach (var url in _profile.Settings.StartupUrls
                             .Select(NormalizeStartupUrl).Where(IsRestorable).Take(20))
                {
                    await NewTabAsync(url!, false);
                    custom = true;
                }
            }
        }
        if (_tabs.Tabs.Count == 0) await NewTabAsync(NewTabUrl, false);
        if (restored > 0) StatusText.Text = $"Sessão restaurada com {restored} aba(s).";
        else if (custom) StatusText.Text = "Sites iniciais abertos.";
        FocusAddress(selectAll: false);
        _ = BackfillBookmarkIconsAsync();
        if (_startupSection is { } section)
        {
            _ = Dispatcher.BeginInvoke(new Action(() => OpenSettings(section)));
        }
    }

    private async Task BackfillBookmarkIconsAsync()
    {
        var saved = await BookmarkIconService.BackfillAsync(_profile, _ =>
        {
            BookmarksBarList.Items.Refresh();
            BookmarksList.Items.Refresh();
        });
        if (saved == 0) return;
        BookmarksBarList.Items.Refresh();
        BookmarksList.Items.Refresh();
    }

    private async Task<BrowserTab> NewTabAsync(string url, bool isPrivate)
    {
        var tab = _tabs.Create(url, isPrivate);
        tab.Title = isPrivate ? "Nova aba privada" : tab.HostKey;
        await EnsureWebViewAsync(tab);
        return tab;
    }

    private async Task EnsureWebViewAsync(BrowserTab tab)
    {
        if (tab.WebView != null) return;
        var view = new WebView2
        {
            Visibility = Visibility.Collapsed,
            ZoomFactor = Math.Clamp(_profile.Settings.ZoomPercent / 100.0, 0.25, 5.0),
            // Sites usually leave their root canvases transparent and only paint individual
            // sections, so this color is what shows through everything else. Chrome, Edge and
            // Brave keep it white regardless of the browser theme; tinting it with the dark
            // window color turned pages like globo.com black.
            DefaultBackgroundColor = System.Drawing.Color.White
        };
        tab.WebView = view;
        WebHostFor(tab).Children.Add(view);
        try
        {
            var environment = await GetEnvironmentAsync(tab.IsPrivate);
            await view.EnsureCoreWebView2Async(environment);
            if (!_tabs.Tabs.Contains(tab) || !ReferenceEquals(tab.WebView, view))
            {
                RemoveViewHost(view);
                view.Dispose();
                return;
            }
            var core = view.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(
                "velar.local", AppPaths.Assets, CoreWebView2HostResourceAccessKind.Allow);
            WireCore(tab, view, core);
            if (!tab.IsPrivate) _extensions.Attach(core);
            tab.IsHibernated = false;
            var target = string.IsNullOrWhiteSpace(tab.Url) ? NewTabUrl : tab.Url;
            view.Source = new Uri(target);
            UpdateWebVisibility();
        }
        catch (Exception ex)
        {
            tab.WebView = null;
            RemoveViewHost(view);
            try { view.Dispose(); } catch { }
            if (ReferenceEquals(_splitTab, tab)) CloseSplit(returnView: false);
            StatusText.Text = "Falha ao iniciar o WebView2: " + ex.Message;
        }
    }

    private Panel WebHostFor(BrowserTab tab) =>
        ReferenceEquals(tab, _splitTab) ? SplitPaneHost : WebHost;

    private void RemoveViewHost(WebView2 view)
    {
        WebHost.Children.Remove(view);
        SplitPaneHost.Children.Remove(view);
    }

    private void AdoptView(WebView2 view, Panel host)
    {
        if (ReferenceEquals(view.Parent, host)) return;
        if (view.Parent is Panel current) current.Children.Remove(view);
        host.Children.Add(view);
    }

    private async Task<CoreWebView2Environment> GetEnvironmentAsync(bool isPrivate)
    {
        if (isPrivate)
        {
            _privateEnv ??= await PrivateEnvironment.CreateAsync();
            return _privateEnv.Environment;
        }
        // Two windows in one process cannot create separate WebView2 environments over the
        // same user data folder, so a torn-off window reuses the main window's environment.
        if (_sharedEnvironment is not null) return _sharedEnvironment;
        return _publicEnv ??= await CoreWebView2Environment.CreateAsync(
            null, AppPaths.WebView2, ExtensionService.CreateOptions());
    }

    private static CoreWebView2PreferredColorScheme SiteColorScheme(Models.ThemeMode mode) => mode switch
    {
        Models.ThemeMode.Dark => CoreWebView2PreferredColorScheme.Dark,
        Models.ThemeMode.Light => CoreWebView2PreferredColorScheme.Light,
        _ => CoreWebView2PreferredColorScheme.Auto
    };

    private async Task PrewarmEnvironmentAsync()
    {
        try
        {
            await GetEnvironmentAsync(false);
        }
        catch (Exception ex)
        {
            // EnsureWebViewAsync shows the failure when the user opens a tab.
            CrashLog.Note("Pré-aquecimento do WebView2 falhou: " + ex.Message);
        }
    }

    private async Task RefreshExtensionBadgesAsync()
    {
        if (!_extensions.IsReady) return;
        IReadOnlyList<InstalledExtension> list;
        try
        {
            list = await _extensions.ListAsync();
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            return;
        }
        var enabled = list.Where(e => e.IsEnabled && e.Pinned).Take(6).ToList();
        _extensionBadges.Clear();
        foreach (var extension in enabled) _extensionBadges.Add(extension);
        ExtensionBar.Visibility = enabled.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _extensionPanelItems.Clear();
        foreach (var extension in list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase))
            _extensionPanelItems.Add(extension);
        ExtensionsListButton.Visibility = list.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void ExtensionBadge_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InstalledExtension extension } button) return;
        if (extension.PopupUrl is { Length: > 0 } popupUrl)
        {
            try
            {
                var environment = await GetEnvironmentAsync(false);
                var window = new ExtensionWindow(environment, popupUrl, extension.Name, compact: true)
                {
                    Owner = this,
                    OpenUrl = target => _ = NewTabAsync(target, false)
                };
                window.Show();
                window.PlaceNear(button);
                return;
            }
            catch (Exception ex) when (ex is InvalidOperationException
                                           or System.Runtime.InteropServices.COMException)
            {
                StatusText.Text = "Falha ao abrir a extensão: " + ex.Message;
            }
        }
        ShowExtensionInfo(extension, button);
    }

    private void ExtensionBadge_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InstalledExtension extension } button) return;
        ShowExtensionInfo(extension, button);
        e.Handled = true;
    }

    private void ShowExtensionInfo(InstalledExtension extension, FrameworkElement target)
    {
        ExtensionPopup.DataContext = extension;
        ExtensionPopup.PlacementTarget = target;
        ExtensionPopupStatus.Text = "";
        ExtensionPopupToggle.IsChecked = extension.IsEnabled;
        ExtensionPopup.IsOpen = true;
    }

    private async void ExtensionPopupToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: InstalledExtension extension } toggle) return;
        var enable = toggle.IsChecked == true;
        try
        {
            await _extensions.SetEnabledAsync(extension.Id, enable);
            ExtensionPopupStatus.Text = enable ? "Extensão ativada." : "Extensão desativada.";
            await RefreshExtensionBadgesAsync();
            ReloadExtensionTabs();
            if (!enable) ExtensionPopup.IsOpen = false;
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            toggle.IsChecked = !enable;
            ExtensionPopupStatus.Text = "Falha ao alterar: " + ex.Message;
        }
    }

    private async void ExtensionPopupRemove_Click(object sender, RoutedEventArgs e)
    {
        if (ExtensionPopup.DataContext is not InstalledExtension extension) return;
        var answer = MessageBox.Show(this, $"Remover a extensão \"{extension.Name}\"?",
            "Velar Browser", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            await _extensions.RemoveAsync(extension.Id);
            ExtensionPopup.IsOpen = false;
            await RefreshExtensionBadgesAsync();
            ReloadExtensionTabs();
            StatusText.Text = $"{extension.Name} removida.";
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            ExtensionPopupStatus.Text = "Falha ao remover: " + ex.Message;
        }
    }

    private void ExtensionPopupSettings_Click(object sender, RoutedEventArgs e)
    {
        ExtensionPopup.IsOpen = false;
        if (ExtensionPopup.DataContext is not InstalledExtension extension) return;
        if (extension.OptionsUrl is { Length: > 0 } optionsUrl)
        {
            _ = NewTabAsync(optionsUrl, false);
            return;
        }
        DeferSettings(SettingsSection.Extensions);
    }

    private void ReloadExtensionTabs()
    {
        foreach (var tab in _tabs.Tabs)
        {
            if (tab.IsPrivate || tab.WebView?.CoreWebView2 is not { } core) continue;
            if (IsInternal(tab.Url)) continue;
            try { core.Reload(); }
            catch (InvalidOperationException) { }
        }
    }

    private void ExtensionPopupClose_Click(object sender, RoutedEventArgs e) =>
        ExtensionPopup.IsOpen = false;

    private void ExtensionsList_Click(object sender, RoutedEventArgs e)
    {
        ExtensionsPanel.PlacementTarget = ExtensionsListButton;
        ExtensionsPanel.IsOpen = true;
        _ = RefreshExtensionBadgesAsync();
    }

    private void ExtensionsPanelClose_Click(object sender, RoutedEventArgs e) =>
        ExtensionsPanel.IsOpen = false;

    private void ExtensionsPanelManage_Click(object sender, RoutedEventArgs e)
    {
        ExtensionsPanel.IsOpen = false;
        DeferSettings(SettingsSection.Extensions);
    }

    private async void ExtensionPin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InstalledExtension extension }) return;
        await _extensions.SetPinnedAsync(extension.Id, !extension.Pinned);
        await RefreshExtensionBadgesAsync();
    }

    private void ExtensionMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InstalledExtension extension }) return;
        ExtensionsPanel.IsOpen = false;
        ShowExtensionInfo(extension, ExtensionsListButton);
    }

    private async Task LoadFaviconAsync(BrowserTab tab, CoreWebView2 core)
    {
        if (!Dispatcher.CheckAccess())
        {
            await Dispatcher.InvokeAsync(() => _ = LoadFaviconAsync(tab, core));
            return;
        }
        try
        {
            var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
            if (stream == null) return;
            using (stream)
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = stream;
                image.EndInit();
                if (image.CanFreeze) image.Freeze();
                if (ReferenceEquals(tab.WebView?.CoreWebView2, core)) tab.Favicon = image;
            }
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
                                       or InvalidOperationException
                                       or ArgumentException
                                       or IOException
                                       or NotSupportedException)
        {
            // A tab can be torn down or navigate away while the icon is decoded.
        }
    }

    // Translates the text already on the page. Keeping the same document means no
    // translate.goog wrapper, no blank band and no Google "unusual traffic" page.
    private async Task StartTranslationAsync(BrowserTab tab, CoreWebView2 core, string target)
    {
        if (!TranslateService.Supports(core.Source ?? tab.Url))
        {
            StatusText.Text = "Esta página não pode ser traduzida.";
            return;
        }
        tab.TranslateDismissed = true;
        StatusText.Text = "Traduzindo a página…";
        if (ReferenceEquals(_tabs.Active, tab))
        {
            TranslateHint.Text = "Traduzindo a página…";
            TranslateNowButton.IsEnabled = false;
            TranslateNowButton.Content = "Traduzindo…";
            TranslateBar.Visibility = Visibility.Visible;
        }
        try
        {
            var raw = await core.ExecuteScriptAsync(PageTranslationScript.Begin());
            var collected = ParseCollectedText(raw);
            if (collected is null || collected.Texts.Length == 0)
            {
                if (!ReferenceEquals(tab.WebView?.CoreWebView2, core)) return;
                tab.TranslateDismissed = false;
                StatusText.Text = "Não há texto nesta página para traduzir.";
                if (ReferenceEquals(_tabs.Active, tab)) RefreshTranslateBar();
                return;
            }
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            var result = await TranslateService.TranslateAsync(collected.Texts, target, cancel.Token);
            if (!ReferenceEquals(tab.WebView?.CoreWebView2, core)) return;
            await core.ExecuteScriptAsync(PageTranslationScript.Apply(collected.Start, result.Texts));
            tab.TranslatedTo = target;
            tab.TranslateDismissed = false;
            StatusText.Text = result.FailedBatches == 0
                ? "Página traduzida para " + LanguageName(target) + "."
                : "Tradução parcial: parte do texto não pôde ser traduzida.";
            if (ReferenceEquals(_tabs.Active, tab)) RefreshTranslateBar();
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException
                                       or JsonException
                                       or TaskCanceledException)
        {
            if (!ReferenceEquals(tab.WebView?.CoreWebView2, core)) return;
            tab.TranslateDismissed = false;
            StatusText.Text = "Não foi possível traduzir esta página.";
            if (ReferenceEquals(_tabs.Active, tab)) RefreshTranslateBar();
        }
    }

    private async Task RestoreTranslationAsync(BrowserTab tab, CoreWebView2 core)
    {
        tab.TranslatedTo = null;
        tab.TranslateDismissed = false;
        try
        {
            await core.ExecuteScriptAsync(PageTranslationScript.Restore());
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            // The tab can close while the original text is being written back.
        }
        StatusText.Text = "Mostrando a página original.";
        if (ReferenceEquals(_tabs.Active, tab)) RefreshTranslateBar();
    }

    private sealed record CollectedText(int Start, string[] Texts);

    private static CollectedText? ParseCollectedText(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw == "null") return null;
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (!root.TryGetProperty("texts", out var texts) || texts.ValueKind != JsonValueKind.Array)
                return null;
            var start = root.TryGetProperty("start", out var startElement)
                        && startElement.TryGetInt32(out var startValue) ? startValue : 0;
            var list = new List<string>();
            foreach (var item in texts.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String) list.Add(item.GetString() ?? "");
            }
            return new CollectedText(start, list.ToArray());
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // New text from infinite scroll and single-page apps comes in batches, throttled by the
    // injected observer. The token is compared so a random page cannot use the browser as a
    // translation proxy.
    private async Task TranslateMoreAsync(BrowserTab tab, CoreWebView2 core, JsonElement root)
    {
        if (!root.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id)) return;
        if (!root.TryGetProperty("texts", out var textsElement)
            || textsElement.ValueKind != JsonValueKind.Array) return;
        if (tab.TranslatedTo is not { } target) return;
        var texts = new List<string>();
        foreach (var item in textsElement.EnumerateArray())
        {
            if (texts.Count >= 80) break;
            var text = item.ValueKind == JsonValueKind.String ? item.GetString() ?? "" : "";
            if (text.Length > TranslateService.MaxTextLength) text = "";
            texts.Add(text);
        }
        if (texts.Count == 0) return;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            var result = await TranslateService.TranslateAsync(texts, target, cancel.Token);
            if (!ReferenceEquals(tab.WebView?.CoreWebView2, core)) return;
            await core.ExecuteScriptAsync(PageTranslationScript.ApplyMore(id, result.Texts));
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException
                                       or TaskCanceledException)
        {
            // The tab navigated or closed before the new text was applied.
        }
    }

    private void WireCore(BrowserTab tab, WebView2 view, CoreWebView2 core)
    {
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.AreDefaultContextMenusEnabled = true;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = true;
        // The vault is the only password store: WebView2's own manager would fill logins
        // without the person asking, so it stays off regardless of the settings.
        core.Profile.IsPasswordAutosaveEnabled = false;
        core.Profile.IsGeneralAutofillEnabled = _profile.Settings.AutofillSuggestions;
        core.Profile.PreferredColorScheme = SiteColorScheme(_profile.Settings.SiteTheme);
        _shields.Attach(tab, core);
        _cosmetics.Attach(tab, core);
        _downloads.Attach(core);
        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(
            "(function(){window.__VELAR__ = " + BuildNewTabConfigJson() + ";})();");
        // The control forwards real browser accelerators into WPF key events, so shortcuts
        // come from actual keyboard input instead of page messages a site could fake.
        view.PreviewKeyDown += (_, e) => OnWebViewKeyDown(tab, e);
        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(PasswordScript);
        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(LanguageScript);
        _ = core.AddScriptToExecuteOnDocumentCreatedAsync(PageTranslationScript.Build(tab.TranslateToken));
        core.FaviconChanged += (_, _) => _ = LoadFaviconAsync(tab, core);
        core.ContextMenuRequested += (_, args) =>
        {
            var pageUri = core.Source;
            if (string.IsNullOrWhiteSpace(pageUri) || IsInternal(pageUri)) return;
            try
            {
                if (!tab.IsPrivate && _passwords.FindForHost(UrlResolver.HostKey(pageUri)) is { } saved)
                {
                    var fill = core.Environment.CreateContextMenuItem(
                        "Preencher senha salva", null, CoreWebView2ContextMenuItemKind.Command);
                    fill.CustomItemSelected += (_, _) =>
                        Dispatcher.BeginInvoke(new Action(() => FillSavedPasswordAsync(core, saved)));
                    args.MenuItems.Add(fill);
                }
                if (tab.TranslatedTo != null)
                {
                    var restore = core.Environment.CreateContextMenuItem(
                        "Mostrar página original", null, CoreWebView2ContextMenuItemKind.Command);
                    restore.CustomItemSelected += (_, _) =>
                        Dispatcher.BeginInvoke(new Action(() => _ = RestoreTranslationAsync(tab, core)));
                    args.MenuItems.Add(restore);
                }
                else if (TranslateService.Supports(pageUri))
                {
                    var item = core.Environment.CreateContextMenuItem(
                        "Traduzir esta página", null, CoreWebView2ContextMenuItemKind.Command);
                    item.CustomItemSelected += (_, _) =>
                        Dispatcher.BeginInvoke(new Action(() =>
                            _ = StartTranslationAsync(tab, core, _profile.Settings.TranslateTarget)));
                    args.MenuItems.Add(item);
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException
                                           or System.Runtime.InteropServices.COMException)
            {
                // The default context menu still works without the extra entries.
            }
        };

        var navSeq = 0L;
        core.NavigationStarting += (_, args) =>
        {
            navSeq++;
            if (tab.AutoRetry) tab.AutoRetry = false;
            else tab.NavFailures = 0;
            tab.IsLoading = true;
            tab.Url = args.Uri;
            tab.DetectedLang = null;
            tab.TranslateDismissed = false;
            tab.TranslatedTo = null;
            if (tab.IsActive)
            {
                LoadingBar.Visibility = Visibility.Visible;
                TranslateBar.Visibility = Visibility.Collapsed;
            }
            if (!IsInternal(args.Uri))
            {
                _ = _cosmetics.ApplyForHostAsync(tab, core, UrlResolver.HostKey(args.Uri));
            }
            if (tab.IsActive) UpdateAddress();
        };
        core.NavigationCompleted += (_, args) =>
        {
            var seq = navSeq;
            _ = HandleNavigationCompletedAsync(tab, core, args, seq, () => navSeq);
        };
        WireNewTabMessages(tab, core);
        core.SourceChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(core.Source)) tab.Url = core.Source;
            if (ReferenceEquals(_tabs.Active, tab))
            {
                UpdateAddress();
                UpdateNavigationButtons();
            }
        };
        core.DocumentTitleChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(core.DocumentTitle)) tab.Title = core.DocumentTitle;
        };
        core.ContainsFullScreenElementChanged += (_, _) =>
        {
            if (!ReferenceEquals(_tabs.Active, tab)) return;
            _pageFullscreen = core.ContainsFullScreenElement;
            if (_pageFullscreen)
            {
                if (!_windowFullscreen)
                {
                    EnterWindowFullscreen();
                    _windowFullscreenFromPage = true;
                }
            }
            else if (_windowFullscreenFromPage)
            {
                LeaveWindowFullscreen();
                _windowFullscreenFromPage = false;
            }
            RefreshImmersive();
        };
        core.ProcessFailed += (_, args) =>
        {
            CrashLog.Note($"ProcessFailed em {tab.Url} ({args.ProcessFailedKind}, " +
                          $"reason {args.Reason})");
            if (args.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
            {
                try { core.Reload(); }
                catch (InvalidOperationException) { }
            }
        };
        core.NewWindowRequested += (_, args) =>
        {
            args.Handled = true;
            if (Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
            {
                _ = NewTabAsync(uri.AbsoluteUri, tab.IsPrivate);
            }
        };
        core.PermissionRequested += (_, args) =>
        {
            if (args.PermissionKind is CoreWebView2PermissionKind.Geolocation
                or CoreWebView2PermissionKind.Notifications)
            {
                args.State = CoreWebView2PermissionState.Deny;
                args.Handled = true;
            }
        };
    }

    private async Task HandleNavigationCompletedAsync(
        BrowserTab tab,
        CoreWebView2 core,
        CoreWebView2NavigationCompletedEventArgs args,
        long seq,
        Func<long> currentSeq)
    {
        try
        {
            tab.IsLoading = false;
            if (ReferenceEquals(_tabs.Active, tab)) LoadingBar.Visibility = Visibility.Collapsed;
            if (args.IsSuccess)
            {
                tab.NavFailures = 0;
                if (!string.IsNullOrWhiteSpace(core.Source))
                {
                    tab.Url = core.Source;
                    tab.Title = string.IsNullOrWhiteSpace(core.DocumentTitle)
                        ? UrlResolver.HostKey(core.Source)
                        : core.DocumentTitle;
                }
                if (!tab.IsPrivate && !IsInternal(tab.Url))
                {
                    _ = RefreshGoogleAccountAsync(core);
                    _profile.AddHistory(tab.Url!, tab.Title);
                    HistoryList.Items.Refresh();
                }
                if (IsNewTab(core.Source))
                {
                    ApplyNewTabConfig(core);
                }
                if (tab.Favicon == null) _ = LoadFaviconAsync(tab, core);
                // Login forms usually reload the same host after submit: only drop the offer
                // once the user actually moved to another site.
                if (_pendingCredential is { } pending &&
                    !string.Equals(UrlResolver.HostKey(tab.Url), pending.Host,
                        StringComparison.OrdinalIgnoreCase))
                {
                    HidePasswordSaveBar();
                }
            }
            else
            {
                var failed = tab.Url ?? "";
                // Redirects, cancelled downloads and superseded navigations abort the previous
                // load. Connection resets are common on heavy sites, so retry transient transport
                // errors before giving up; HTTP/certificate failures go straight to the error page.
                if (!IsInternal(failed) && IsTransientFailure(args.WebErrorStatus))
                {
                    tab.NavFailures++;
                    CrashLog.Note($"Navegação falhou em {failed} ({args.WebErrorStatus}); tentativa {tab.NavFailures}");
                    if (tab.NavFailures <= 2)
                    {
                        tab.IsLoading = true;
                        if (ReferenceEquals(_tabs.Active, tab)) LoadingBar.Visibility = Visibility.Visible;
                        await Task.Delay(tab.NavFailures == 1 ? 900 : 1800);
                        if (seq == currentSeq() && ReferenceEquals(tab.WebView?.CoreWebView2, core))
                        {
                            tab.AutoRetry = true;
                            try { core.Navigate(failed); }
                            catch (Exception ex) when (ex is InvalidOperationException
                                                           or System.Runtime.InteropServices.COMException)
                            {
                                // The tab was closed while waiting to retry.
                                tab.AutoRetry = false;
                            }
                        }
                        return;
                    }
                    tab.NavFailures = 0;
                    await Task.Delay(300);
                    if (seq == currentSeq() && ReferenceEquals(tab.WebView?.CoreWebView2, core))
                    {
                        var errorUrl =
                            $"https://velar.local/error.html?url={Uri.EscapeDataString(failed)}&code={args.WebErrorStatus}";
                        try { core.Navigate(errorUrl); }
                        catch (Exception ex) when (ex is InvalidOperationException
                                                       or System.Runtime.InteropServices.COMException)
                        {
                            // The tab was closed before the error page opened.
                        }
                    }
                }
            }
            if (ReferenceEquals(_tabs.Active, tab))
            {
                UpdateAddress();
                UpdateNavigationButtons();
                UpdateBookmarkButton();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException
                                       or ObjectDisposedException)
        {
            // The tab or its WebView2 was torn down during the awaited retry.
        }
    }

    private static bool IsTransientFailure(CoreWebView2WebErrorStatus status) => status is
        CoreWebView2WebErrorStatus.ConnectionAborted
        or CoreWebView2WebErrorStatus.ConnectionReset
        or CoreWebView2WebErrorStatus.Disconnected
        or CoreWebView2WebErrorStatus.Timeout
        or CoreWebView2WebErrorStatus.ServerUnreachable;

    private void WireNewTabMessages(BrowserTab tab, CoreWebView2 core)
    {
        core.WebMessageReceived += (_, e) =>
        {
            try
            {
                using var doc = JsonDocument.Parse(e.WebMessageAsJson);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var type)) return;
                // Any page can post to chrome.webview and only the internal pages may drive
                // the browser UI or settings. Sites still send password offers and language
                // hints, which carry their own data and are handled below.
                var command = type.GetString();
                var trusted = IsInternal(e.Source) || IsInternal(tab.Url) || IsInternal(core.Source);
                if (!trusted && command is not ("velar-credential-offer" or "velar-lang"
                                                or "velar-translate-more")) return;
                switch (command)
                {
                    case "velar-open":
                        if (ReadHttpUrl(root, "url") is { } openUrl)
                        {
                            _ = NewTabAsync(openUrl, tab.IsPrivate);
                        }
                        break;
                    case "velar-navigate":
                        if (ReadHttpUrl(root, "url") is { } goUrl)
                        {
                            if (ReferenceEquals(_tabs.Active, tab) && tab.WebView?.CoreWebView2 is { } navCore)
                            {
                                navCore.Navigate(goUrl);
                            }
                            else
                            {
                                _ = NewTabAsync(goUrl, tab.IsPrivate);
                            }
                        }
                        break;
                    case "velar-bookmarks":
                        ShowPanel(PanelKind.Bookmarks);
                        break;
                    case "velar-history":
                        OpenHistoryPage();
                        break;
                    case "velar-settings":
                        OpenSettings(SettingsSection.Appearance);
                        break;
                    case "velar-credential-offer":
                        OfferCredentialSave(tab, core, root);
                        break;
                    case "velar-lang":
                        OfferTranslation(tab, core, ReadString(root, "lang"));
                        break;
                    case "velar-translate-more":
                        if (ReadString(root, "token") == tab.TranslateToken)
                        {
                            _ = TranslateMoreAsync(tab, core, root);
                        }
                        break;
                    case "velar-pref":
                        if (ReadPreference(root) is { } pref)
                        {
                            ApplyPreference(pref.Key, pref.Value);
                        }
                        break;
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException
                                           or ArgumentException or FormatException)
            {
                // Ignore malformed messages from the internal page.
            }
        };
    }

    private static string? ReadHttpUrl(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return null;
        var text = value.GetString();
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri)) return null;
        return uri.Scheme is "http" or "https" ? uri.AbsoluteUri : null;
    }

    private static (string Key, string Value)? ReadPreference(JsonElement root)
    {
        if (!root.TryGetProperty("key", out var key) || key.ValueKind != JsonValueKind.String) return null;
        if (!root.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.String) return null;
        return (key.GetString() ?? "", value.GetString() ?? "");
    }

    private void OnWebViewKeyDown(BrowserTab tab, KeyEventArgs e)
    {
        if (!ReferenceEquals(_tabs.Active, tab)) return;
        if (TryShortcut(e.Key)) e.Handled = true;
        else if (e.Key == Key.F5)
        {
            ReloadActive();
            e.Handled = true;
        }
        else if (e.Key == Key.F11)
        {
            ToggleWindowFullscreen();
            e.Handled = true;
        }
    }

    private void ApplyPreference(string key, string value)
    {
        switch (key)
        {
            case "background" when value is "photo" or "dark" or "light":
                _profile.Settings.NewTabBackground = value;
                _profile.Save();
                PushNewTabConfig();
                break;
            case "engine" when value is "Google" or "DuckDuckGo" or "Bing" or "Brave":
                _profile.Settings.SearchEngine = value;
                _profile.Save();
                PushNewTabConfig();
                break;
        }
    }

    private void OnTabsChanged()
    {
        var alive = _tabs.Tabs
            .Select(t => (object?)t.WebView)
            .Where(w => w != null)
            .ToHashSet();
        for (var i = WebHost.Children.Count - 1; i >= 0; i--)
        {
            if (WebHost.Children[i] is WebView2 web && !alive.Contains(web))
            {
                WebHost.Children.RemoveAt(i);
            }
        }
        if (_splitTab is { } split && (!_tabs.Tabs.Contains(split) || split.WebView == null))
        {
            CloseSplit(returnView: false);
        }
        if (_splitPrimary is { } primary && !_tabs.Tabs.Contains(primary))
        {
            CloseSplit();
        }
        UpdateWebVisibility();
    }

    private void OnActiveChanged(BrowserTab? tab)
    {
        HidePasswordSaveBar();
        TranslateBar.Visibility = Visibility.Collapsed;
        UpdateSplitPaneVisibility();
        UpdateImmersiveFromActiveTab();
        UpdateAddress();
        UpdateShieldUi();
        UpdateBookmarkButton();
        UpdateNavigationButtons();
        if (tab == null) return;
        BringTabIntoView(tab);
        RefreshTranslateBar();
        tab.LastAccess = DateTime.UtcNow;
        LoadingBar.Visibility = tab.IsLoading ? Visibility.Visible : Visibility.Collapsed;
        if (tab.WebView == null)
        {
            _ = EnsureWebViewAsync(tab);
        }
        else
        {
            if (tab.WebView.CoreWebView2 is { IsSuspended: true } core)
            {
                core.Resume();
                core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
            }
            tab.WebView.Focus();
        }
    }

    private void UpdateWebVisibility()
    {
        foreach (var tab in _tabs.Tabs)
        {
            if (tab.WebView == null) continue;
            var visible = ReferenceEquals(tab, _tabs.Active) || ReferenceEquals(tab, _splitTab);
            tab.WebView.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            try
            {
                if (tab.WebView.CoreWebView2 is { IsSuspended: false } core)
                {
                    core.MemoryUsageTargetLevel = visible
                        ? CoreWebView2MemoryUsageTargetLevel.Normal
                        : CoreWebView2MemoryUsageTargetLevel.Low;
                }
            }
            catch (InvalidOperationException)
            {
                // The WebView can be shutting down while visibility changes.
            }
        }
    }

    private void CloseTab(BrowserTab tab)
    {
        if (ReferenceEquals(_tabs.Active, tab) && _pageFullscreen)
        {
            _pageFullscreen = false;
            if (_windowFullscreenFromPage)
            {
                LeaveWindowFullscreen();
                _windowFullscreenFromPage = false;
            }
            RefreshImmersive();
        }
        BrowserTab? promote = null;
        if (ReferenceEquals(tab, _splitTab))
        {
            CloseSplit(returnView: false);
        }
        else if (_splitTab != null && ReferenceEquals(tab, _splitPrimary))
        {
            promote = _splitTab;
            CloseSplit();
        }
        var view = tab.WebView;
        tab.WebView = null;
        if (view != null)
        {
            RemoveViewHost(view);
            try { view.Dispose(); } catch { }
        }
        _cosmetics.Forget(tab);
        _tabs.Close(tab);
        if (promote != null && _tabs.Tabs.Contains(promote)) _tabs.Select(promote);
        if (_tabs.Tabs.Count == 0 && !_closing)
        {
            _ = NewTabAsync(NewTabUrl, false);
        }
    }

    private void HibernateIdleTabs()
    {
        // Suspend background tabs quickly (Chromium keeps their JS alive without rendering),
        // then discard them entirely after the configured idle time. Tabs playing audio stay
        // untouched so YouTube and music sites never pause on their own.
        var suspendCutoff = DateTime.UtcNow.AddMinutes(-2);
        foreach (var tab in _tabs.Tabs)
        {
            if (ReferenceEquals(tab, _tabs.Active) || ReferenceEquals(tab, _splitTab) || tab.IsLoading) continue;
            var core = tab.WebView?.CoreWebView2;
            if (core == null || core.IsSuspended || tab.LastAccess > suspendCutoff) continue;
            if (core.IsDocumentPlayingAudio) continue;
            try
            {
                core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
                _ = core.TrySuspendAsync();
            }
            catch (InvalidOperationException) { }
        }

        foreach (var tab in TabHibernator.FindIdle(_tabs.Tabs, _tabs.Active,
                     _profile.Settings.HibernateMinutes, DateTime.UtcNow))
        {
            if (ReferenceEquals(tab, _splitTab)) continue;
            if (tab.WebView?.CoreWebView2 is { IsDocumentPlayingAudio: true }) continue;
            var view = tab.WebView;
            tab.WebView = null;
            if (view != null)
            {
                RemoveViewHost(view);
                try { view.Dispose(); } catch { }
            }
            tab.IsHibernated = true;
            if (string.IsNullOrWhiteSpace(tab.Title)) tab.Title = UrlResolver.HostKey(tab.Url);
        }
    }

    private void OnBlocked(BrowserTab tab)
    {
        if (Interlocked.Exchange(ref _blockedUpdatePending, 1) == 1) return;
        Dispatcher.InvokeAsync(() =>
        {
            Interlocked.Exchange(ref _blockedUpdatePending, 0);
            UpdateStats();
            if (ReferenceEquals(_tabs.Active, tab))
            {
                ShieldCountText.Text = tab.BlockedCount.ToString();
            }
        }, DispatcherPriority.Background);
    }

    private void UpdateStats()
    {
        BlockedText.Text = $"Bloqueados: {_profile.Settings.TotalBlocked}";
        RamText.Text = $"RAM: {Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024)} MB";
        if (_tabs.Active is { } tab) ShieldCountText.Text = tab.BlockedCount.ToString();
    }

    private void UpdateShieldUi()
    {
        var tab = _tabs.Active;
        var host = tab?.HostKey ?? "";
        var enabled = _profile.IsShieldEnabled(host);
        ShieldGlyph.Foreground = (Brush)FindResource(enabled ? "ShieldOn" : "ShieldOff");
        ShieldButton.ToolTip = enabled
            ? $"Escudo ativo para {host}. Clique para desativar."
            : $"Escudo desativado para {host}. Clique para ativar.";
        ShieldButton.Opacity = enabled ? 1 : 0.6;
    }

    private void UpdateAddress()
    {
        var tab = _tabs.Active;
        if (AddressInput.IsKeyboardFocused) return;
        AddressInput.Text = DisplayAddress(tab?.Url);
        SecurityGlyph.Text = (tab?.Url ?? "").StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? "\uE72E"
            : "\uE946";
    }

    private static string DisplayAddress(string? url)
    {
        if (string.IsNullOrEmpty(url)) return "";
        if (url.Contains("velar.local/newtab.html", StringComparison.OrdinalIgnoreCase)) return "";
        if (url.Contains("velar.local/error.html", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var query = new Uri(url).Query.TrimStart('?');
                foreach (var part in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var pair = part.Split('=', 2);
                    if (pair.Length == 2 && pair[0] == "url") return Uri.UnescapeDataString(pair[1]);
                }
            }
            catch
            {
                // Show the raw address when the query cannot be parsed.
            }
        }
        return url;
    }

    private void UpdateNavigationButtons()
    {
        var core = _tabs.Active?.WebView?.CoreWebView2;
        BackButton.IsEnabled = core?.CanGoBack == true;
        ForwardButton.IsEnabled = core?.CanGoForward == true;
    }

    private void UpdateBookmarkButton()
    {
        var url = _tabs.Active?.Url;
        var saved = !string.IsNullOrEmpty(url) && _profile.IsBookmarked(url);
        BookmarkButton.Content = saved ? "★" : "☆";
        BookmarkButton.Foreground = saved ? (Brush)FindResource("Accent") : (Brush)FindResource("TextPrimary");
    }

    private void NavigateAddress(string input)
    {
        input = UrlResolver.NormalizeUserInput(input);
        if (input.Length == 0) return;
        Uri uri;
        try { uri = UrlResolver.Resolve(input, _profile.Settings.SearchTemplate); }
        catch { return; }
        if (_profile.Settings.HttpsOnly) uri = UrlResolver.UpgradeToHttps(uri);
        var tab = _tabs.Active;
        if (tab == null)
        {
            _ = NewTabAsync(uri.AbsoluteUri, false);
            return;
        }
        if (tab.WebView?.CoreWebView2 is { } core)
        {
            core.Navigate(uri.AbsoluteUri);
        }
        else
        {
            tab.Url = uri.AbsoluteUri;
            _ = EnsureWebViewAsync(tab);
        }
        AddressInput.Text = uri.AbsoluteUri;
        Keyboard.ClearFocus();
        StatusText.Text = uri.AbsoluteUri;
    }

    private void FocusAddress(bool selectAll)
    {
        AddressInput.Focus();
        Keyboard.Focus(AddressInput);
        if (selectAll) AddressInput.SelectAll();
        else AddressInput.CaretIndex = AddressInput.Text.Length;
    }

    private void ReloadActive()
    {
        var core = _tabs.Active?.WebView?.CoreWebView2;
        if (core == null) return;
        try { core.Reload(); } catch { }
    }

    private void ToggleBookmark()
    {
        var tab = _tabs.Active;
        if (tab?.Url is null || IsInternal(tab.Url)) return;
        if (_profile.IsBookmarked(tab.Url))
        {
            var existing = _profile.Bookmarks.FirstOrDefault(b =>
                string.Equals(b.Url, tab.Url, StringComparison.OrdinalIgnoreCase));
            if (existing != null) _profile.RemoveBookmark(existing.Id);
            StatusText.Text = "Favorito removido.";
        }
        else
        {
            var bookmark = _profile.AddBookmark(tab.Url, tab.Title);
            SaveBookmarkIcon(bookmark, tab);
            _profile.Save();
            StatusText.Text = "Página adicionada aos favoritos.";
        }
        BookmarksList.Items.Refresh();
        BookmarksBarList.Items.Refresh();
        UpdateBookmarkButton();
        PushNewTabConfig();
    }

    private void SaveBookmarkIcon(Bookmark bookmark, BrowserTab tab)
    {
        if (tab.Favicon is not BitmapSource source) return;
        try
        {
            var folder = Path.Combine(AppPaths.Root, "icons", "bookmarks");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, bookmark.Id + ".png");
            using (var stream = File.Create(path))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                encoder.Save(stream);
            }
            bookmark.IconFile = path;
            bookmark.ResetIconCache();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or ArgumentException or NotSupportedException)
        {
            // The bookmark is still saved; the list falls back to the letter tile.
        }
    }

    private void ApplyBookmarksBar()
    {
        if (BookmarksBar is null) return;
        var show = _profile.Settings.ShowBookmarksBar && !_immersive;
        BookmarksBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        BookmarksChromeRow.Height = show ? GridLength.Auto : new GridLength(0);
        if (BookmarksBarToggleItem != null) BookmarksBarToggleItem.IsChecked = _profile.Settings.ShowBookmarksBar;
        if (show) BookmarksBarList.Items.Refresh();
    }

    private void BookmarksBar_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: Bookmark bookmark }) return;
        if (string.IsNullOrWhiteSpace(bookmark.Url)) return;
        if (_tabs.Active?.WebView?.CoreWebView2 is { } core)
        {
            core.Navigate(bookmark.Url);
        }
        else
        {
            _ = NewTabAsync(bookmark.Url, false);
        }
    }

    private void BookmarksBarMenu_Click(object sender, RoutedEventArgs e)
    {
        _profile.Settings.ShowBookmarksBar = BookmarksBarToggleItem.IsChecked;
        _profile.Save();
        ApplyBookmarksBar();
    }

    private void BookmarksBarManage_Click(object sender, RoutedEventArgs e) =>
        ShowPanel(PanelKind.Bookmarks);

    private void BookmarksBarOpenAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var bookmark in _profile.Bookmarks.Take(6))
        {
            if (IsRestorable(bookmark.Url)) _ = NewTabAsync(bookmark.Url, false);
        }
    }

    private bool TryShortcut(Key key) => TryShortcut(
        key,
        (Keyboard.Modifiers & ModifierKeys.Control) != 0,
        (Keyboard.Modifiers & ModifierKeys.Shift) != 0);

    private bool TryShortcut(Key key, bool ctrl, bool shift)
    {
        if (ctrl && shift && key == Key.E)
        {
            TabRailToggle_Click(this, new RoutedEventArgs());
            return true;
        }
        if (!ctrl) return false;
        switch (key)
        {
            case Key.T:
                _ = NewTabAsync(NewTabUrl, false);
                FocusAddress(selectAll: true);
                return true;
            case Key.W:
                if (_tabs.Active is { } active) CloseTab(active);
                return true;
            case Key.L:
                FocusAddress(selectAll: true);
                return true;
            case Key.R:
                ReloadActive();
                return true;
            case Key.D:
                ToggleBookmark();
                return true;
            case Key.H when !shift:
                OpenHistoryPage();
                return true;
            case Key.Tab:
                CycleTab((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? -1 : 1);
                return true;
            case Key.OemComma:
                OpenSettings(SettingsSection.Appearance);
                return true;
            case Key.OemPlus:
                ZoomStep(1);
                return true;
            case Key.OemMinus:
                ZoomStep(-1);
                return true;
            case Key.D0:
                SetZoom(100);
                return true;
            default:
                return false;
        }
    }

    private void CycleTab(int direction)
    {
        if (_tabs.Tabs.Count < 2) return;
        var index = _tabs.Active == null ? 0 : _tabs.Tabs.IndexOf(_tabs.Active);
        var next = (index + direction + _tabs.Tabs.Count) % _tabs.Tabs.Count;
        _tabs.Select(_tabs.Tabs[next]);
    }

    private void ShowPanel(PanelKind kind)
    {
        PanelHost.Visibility = Visibility.Visible;
        HistoryPanel.Visibility = kind == PanelKind.History ? Visibility.Visible : Visibility.Collapsed;
        BookmarksPanel.Visibility = kind == PanelKind.Bookmarks ? Visibility.Visible : Visibility.Collapsed;
        DownloadsPanel.Visibility = kind == PanelKind.Downloads ? Visibility.Visible : Visibility.Collapsed;
        if (kind == PanelKind.History) HistoryList.Items.Refresh();
        if (kind == PanelKind.Bookmarks) BookmarksList.Items.Refresh();
    }

    private static bool Matches<T>(T? item, string filter, Func<T, string> title, Func<T, string> url) where T : class
    {
        if (item == null) return false;
        if (string.IsNullOrWhiteSpace(filter)) return true;
        return title(item).Contains(filter, StringComparison.OrdinalIgnoreCase)
               || url(item).Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private static T? FindAncestor<T>(DependencyObject? source) where T : DependencyObject
    {
        while (source != null)
        {
            if (source is T match) return match;
            source = ParentOf(source);
        }
        return null;
    }

    private static DependencyObject? ParentOf(DependencyObject source)
    {
        try
        {
            if (source is Visual or System.Windows.Media.Media3D.Visual3D) return VisualTreeHelper.GetParent(source);
            if (source is FrameworkContentElement content) return content.Parent;
            return LogicalTreeHelper.GetParent(source);
        }
        catch
        {
            return null;
        }
    }

    private static bool IsInternal(string? url) =>
        url != null && url.StartsWith("https://velar.local/", StringComparison.OrdinalIgnoreCase);

    private static bool IsRestorable(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !IsInternal(url);

    private static string? NormalizeStartupUrl(string? raw)
    {
        var text = raw?.Trim();
        if (string.IsNullOrEmpty(text)) return null;
        if (!text.Contains("://", StringComparison.Ordinal)) text = "https://" + text;
        return IsRestorable(text) ? text : null;
    }

    private static bool IsNewTab(string? url) =>
        url != null && url.Contains("velar.local/newtab.html", StringComparison.OrdinalIgnoreCase);

    private void LoadLogo()
    {
        var path = Path.Combine(AppPaths.Assets, "logo.png");
        try
        {
            if (!File.Exists(path)) throw new FileNotFoundException(path);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            TitleLogo.Source = image;
            RailLogo.Source = image;
        }
        catch
        {
            TitleLogo.Visibility = Visibility.Collapsed;
            LogoFallback.Visibility = Visibility.Visible;
            RailLogo.Visibility = Visibility.Collapsed;
            RailLogoFallback.Visibility = Visibility.Visible;
        }
    }

    private string BuildNewTabConfigJson()
    {
        var sites = _profile.Bookmarks
            .Take(6)
            .Select(b => new { title = b.Title, url = b.Url })
            .ToArray();
        return JsonSerializer.Serialize(new
        {
            searchTemplate = _profile.Settings.SearchTemplate,
            engine = _profile.Settings.SearchEngine,
            theme = _theme.IsDark ? "dark" : "light",
            background = _profile.Settings.NewTabBackground,
            accent = ThemeService.HexFor(_profile.Settings.AccentColor),
            sites
        });
    }

    private void ApplyNewTabConfig(CoreWebView2 core)
    {
        try
        {
            _ = core.ExecuteScriptAsync(
                "window.__VELAR__ = " + BuildNewTabConfigJson() +
                "; if (window.velarApply) window.velarApply(window.__VELAR__);");
        }
        catch (InvalidOperationException)
        {
            // The tab was closed while the configuration was being pushed.
        }
    }

    private void PushNewTabConfig()
    {
        var json = BuildNewTabConfigJson();
        foreach (var tab in _tabs.Tabs)
        {
            var core = tab.WebView?.CoreWebView2;
            if (core == null || !IsNewTab(core.Source)) continue;
            try
            {
                _ = core.ExecuteScriptAsync(
                    "window.__VELAR__ = " + json +
                    "; if (window.velarApply) window.velarApply(window.__VELAR__);");
            }
            catch (InvalidOperationException)
            {
                // A tab can be torn down between the null check and the script call.
            }
        }
    }

    private void ApplyTabLayout()
    {
        var vertical = _profile.Settings.VerticalTabs;
        var collapsed = vertical && _profile.Settings.TabRailCollapsed;
        var compact = _profile.Settings.CompactTabs;
        var railWidth = compact ? 68 : Math.Clamp(_profile.Settings.TabRailWidth, MinRailWidth, MaxRailWidth);
        var railRight = _profile.Settings.VerticalTabsRight;
        var railVisible = vertical && !collapsed && !_immersive;
        HomeButton.Visibility = _profile.Settings.ShowHomeButton ? Visibility.Visible : Visibility.Collapsed;
        TabRailScroll.VerticalScrollBarVisibility = _profile.Settings.RailScrollbars
            ? ScrollBarVisibility.Auto
            : ScrollBarVisibility.Hidden;
        TabStrip.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        NewTabButton.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        LogoPanel.Visibility = vertical ? Visibility.Collapsed : Visibility.Visible;
        TabRail.Visibility = railVisible ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetColumn(TabRail, railRight ? 4 : 0);
        Grid.SetColumn(RailSplitter, railRight ? 3 : 1);
        TabRail.BorderThickness = railRight ? new Thickness(1, 0, 0, 0) : new Thickness(0, 0, 1, 0);
        RailSplitter.Visibility = railVisible && !compact ? Visibility.Visible : Visibility.Collapsed;
        SideRailLeftColumn.MinWidth = railVisible && !railRight ? MinRailWidth : 0;
        SideRailLeftColumn.MaxWidth = railVisible && !railRight ? MaxRailWidth : double.PositiveInfinity;
        SideRailRightColumn.MinWidth = railVisible && railRight ? MinRailWidth : 0;
        SideRailRightColumn.MaxWidth = railVisible && railRight ? MaxRailWidth : double.PositiveInfinity;
        SideRailLeftColumn.Width = new GridLength(railVisible && !railRight ? railWidth : 0);
        SideRailRightColumn.Width = new GridLength(railVisible && railRight ? railWidth : 0);
        SideRailLeftSplitterColumn.Width = new GridLength(railVisible && !railRight && !compact ? 5 : 0);
        SideRailRightSplitterColumn.Width = new GridLength(railVisible && railRight && !compact ? 5 : 0);
        TabRailToggle.Visibility = vertical ? Visibility.Visible : Visibility.Collapsed;
        TabRailToggle.Content = collapsed ? "\uE76C" : "\uE76B";
        TabRailToggle.ToolTip = collapsed ? "Mostrar barra de abas" : "Soltar barra de abas";
        TabModeButton.Content = vertical ? "\uE8A0" : "\uE700";
        TabModeButton.ToolTip = vertical ? "Usar abas no topo" : "Usar abas laterais";
        MenuVerticalTabs.IsChecked = vertical;
        UpdateRailCompactState();
    }

    private bool _pageFullscreen;
    private bool _windowFullscreen;
    private bool _windowFullscreenFromPage;
    private bool _immersive;
    private bool _panelWasOpen;

    private void RefreshImmersive()
    {
        var on = _pageFullscreen || _windowFullscreen;
        if (on == _immersive) return;
        _immersive = on;
        TitleChromeRow.Height = on ? new GridLength(0) : new GridLength(36);
        ToolbarChromeRow.Height = on ? new GridLength(0) : new GridLength(40);
        StatusChromeRow.Height = on ? new GridLength(0) : new GridLength(22);
        StatusBar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        ExitFullscreenButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on && PanelHost.Visibility == Visibility.Visible)
        {
            _panelWasOpen = true;
            PanelHost.Visibility = Visibility.Collapsed;
        }
        else if (!on && _panelWasOpen)
        {
            _panelWasOpen = false;
            PanelHost.Visibility = Visibility.Visible;
        }
        ApplyTabLayout();
        ApplyBookmarksBar();
    }

    private void UpdateImmersiveFromActiveTab()
    {
        _pageFullscreen = _tabs.Active?.WebView?.CoreWebView2?.ContainsFullScreenElement == true;
        if (!_pageFullscreen && _windowFullscreenFromPage)
        {
            LeaveWindowFullscreen();
            _windowFullscreenFromPage = false;
        }
        RefreshImmersive();
    }

    private void ExitFullscreen_Click(object sender, RoutedEventArgs e)
    {
        _windowFullscreenFromPage = false;
        if (_windowFullscreen) LeaveWindowFullscreen();
        if (_tabs.Active?.WebView?.CoreWebView2 is { } core)
        {
            try { _ = core.ExecuteScriptAsync("document.exitFullscreen && document.exitFullscreen();"); }
            catch (InvalidOperationException) { }
        }
        _pageFullscreen = false;
        RefreshImmersive();
    }

    private Rect _restoreBounds = Rect.Empty;
    private WindowState _restoreState = WindowState.Normal;

    private void ToggleWindowFullscreen()
    {
        if (_windowFullscreen) LeaveWindowFullscreen();
        else EnterWindowFullscreen();
        RefreshImmersive();
    }

    private void EnterWindowFullscreen()
    {
        _windowFullscreen = true;
        _restoreState = WindowState;
        _restoreBounds = _restoreState == WindowState.Normal
            ? new Rect(Left, Top, Width, Height)
            : Rect.Empty;
        WindowState = WindowState.Normal;
        var bounds = MonitorBounds();
        if (bounds is { } rect)
        {
            Left = rect.Left;
            Top = rect.Top;
            Width = rect.Width;
            Height = rect.Height;
        }
        Topmost = true;
    }

    private void LeaveWindowFullscreen()
    {
        _windowFullscreen = false;
        Topmost = false;
        if (_restoreState == WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
        else if (_restoreBounds is { IsEmpty: false } bounds)
        {
            Left = bounds.Left;
            Top = bounds.Top;
            Width = bounds.Width;
            Height = bounds.Height;
        }
        _restoreBounds = Rect.Empty;
    }

    private Rect? MonitorBounds()
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return null;
        var monitor = MonitorFromWindow(handle, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return null;
        var toDip = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice;
        if (toDip is null)
        {
            return new Rect(0, 0, info.rcMonitor.Right - info.rcMonitor.Left,
                info.rcMonitor.Bottom - info.rcMonitor.Top);
        }
        var topLeft = toDip.Value.Transform(new Point(info.rcMonitor.Left, info.rcMonitor.Top));
        var bottomRight = toDip.Value.Transform(new Point(info.rcMonitor.Right, info.rcMonitor.Bottom));
        return new Rect(topLeft, bottomRight);
    }

    private HwndSource? _hwndSource;

    private const int WmGetMinMaxInfo = 0x0024;

    private IntPtr MaximizeWorkAreaProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmGetMinMaxInfo) return IntPtr.Zero;
        var monitor = MonitorFromWindow(hwnd, 2);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        mmi.ptMaxPosition.X = info.rcWork.Left - info.rcMonitor.Left;
        mmi.ptMaxPosition.Y = info.rcWork.Top - info.rcMonitor.Top;
        mmi.ptMaxSize.X = info.rcWork.Right - info.rcWork.Left;
        mmi.ptMaxSize.Y = info.rcWork.Bottom - info.rcWork.Top;
        Marshal.StructureToPtr(mmi, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int virtualKey);

    private const double MinRailWidth = 64;
    private const double MaxRailWidth = 420;
    private const double CompactRailThreshold = 150;

    private void UpdateRailCompactState()
    {
        RailCompact = TabRail.Visibility == Visibility.Visible && TabRail.ActualWidth < CompactRailThreshold;
    }

    private void TabRail_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateRailCompactState();

    private void RailSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (TabRail.Visibility != Visibility.Visible) return;
        var width = Math.Clamp(TabRail.ActualWidth, MinRailWidth, MaxRailWidth);
        if (_profile.Settings.VerticalTabsRight) SideRailRightColumn.Width = new GridLength(width);
        else SideRailLeftColumn.Width = new GridLength(width);
        _profile.Settings.TabRailWidth = width;
        _profile.Save();
        UpdateRailCompactState();
    }

    private void OpenSettings(SettingsSection section)
    {
        var siteThemeBefore = _profile.Settings.SiteTheme;
        var dialog = new SettingsWindow(_profile, _theme, _rules, _extensions)
        {
            Owner = this,
            InitialSection = section,
            OpenUrl = url => _ = NewTabAsync(url, false),
            ClearDataAsync = ClearBrowsingDataAsync,
            CoreProvider = () => _tabs.Active?.WebView?.CoreWebView2,
            Passwords = _passwords,
            ReloadExtensions = ReloadExtensionTabs
        };
        if (dialog.ShowDialog() != true) return;
        _theme.Apply(_profile.Settings.Theme, _profile.Settings.AccentColor);
        ApplyTabLayout();
        ApplyBookmarksBar();
        PushNewTabConfig();
        foreach (var tab in _tabs.Tabs)
        {
            if (tab.WebView?.CoreWebView2 is not { } core) continue;
            core.Profile.IsPasswordAutosaveEnabled = false;
            core.Profile.IsGeneralAutofillEnabled = _profile.Settings.AutofillSuggestions;
            core.Profile.PreferredColorScheme = SiteColorScheme(_profile.Settings.SiteTheme);
        }
        if (siteThemeBefore != _profile.Settings.SiteTheme)
        {
            // Pages that already rendered keep the old scheme until they fetch again;
            // reloading is what makes the choice visible right away.
            foreach (var tab in _tabs.Tabs)
                tab.WebView?.Reload();
        }
        _ = RefreshExtensionBadgesAsync();
        HistoryList.Items.Refresh();
        BookmarksList.Items.Refresh();
        UpdateBookmarkButton();
        UpdateStats();
        StatusText.Text = "Configurações salvas.";
    }

    private static string FormatVersion(string version) =>
        DateTimeOffset.TryParse(version, out var parsed)
            ? parsed.LocalDateTime.ToString("dd/MM/yyyy")
            : version;

    // ---------------------------------------------------------------- events

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // Preview tunneling is used because the tab strip's ScrollViewer marks the
        // bubbling mouse down as handled, which left the empty title area undraggable.
        var source = e.OriginalSource as DependencyObject;
        if (FindAncestor<Button>(source) != null || FindAncestor<ItemsControl>(source) != null) return;
        if (e.ButtonState != MouseButtonState.Pressed) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            e.Handled = true;
            return;
        }
        e.Handled = true;
        if (WindowState == WindowState.Maximized)
        {
            var cursor = e.GetPosition(this);
            var ratio = ActualWidth > 0 ? cursor.X / ActualWidth : 0.5;
            WindowState = WindowState.Normal;
            UpdateLayout();
            var toDip = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
            var screen = toDip.Transform(PointToScreen(cursor));
            Left = screen.X - ActualWidth * ratio;
            Top = screen.Y - cursor.Y;
            var maxLeft = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - ActualWidth;
            var maxTop = SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - ActualHeight;
            Left = Math.Clamp(Left, SystemParameters.VirtualScreenLeft, Math.Max(SystemParameters.VirtualScreenLeft, maxLeft));
            Top = Math.Clamp(Top, SystemParameters.VirtualScreenTop, Math.Max(SystemParameters.VirtualScreenTop, maxTop));
            UpdateLayout();
        }
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private void TabRoot_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (FindAncestor<Button>(source) != null) return;
        if (sender is FrameworkElement { DataContext: BrowserTab tab })
        {
            Keyboard.ClearFocus();
            _tabs.Select(tab);
            _tearTab = tab;
            _tearOrigin = e.GetPosition(this);
            _tearArmed = true;
            // Capture keeps receiving moves after the pointer leaves the window, which is
            // exactly when a tab is being pulled out to become its own window.
            Mouse.Capture(this, CaptureMode.SubTree);
            e.Handled = true;
        }
    }

    private void Window_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_tearArmed) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndTabTear();
            return;
        }
        var point = e.GetPosition(this);
        if (!_tearDragging && Math.Abs(point.X - _tearOrigin.X) < 6 && Math.Abs(point.Y - _tearOrigin.Y) < 6) return;
        _tearDragging = true;
    }

    private void Window_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (!_tearArmed) return;
        var tab = _tearTab;
        var dragging = _tearDragging;
        // Releasing anywhere outside the tab strip (e.g. pulling a lateral tab to the
        // right into the page) turns the tab into its own window, like Chrome/Brave.
        var outside = tab != null && dragging && !ActiveStripBounds().Contains(e.GetPosition(this));
        EndTabTear();
        if (tab != null && outside) DetachTab(tab);
    }

    private Rect ActiveStripBounds()
    {
        var strip = (_profile.Settings.VerticalTabs && TabRail.Visibility == Visibility.Visible
            ? (FrameworkElement)TabRail
            : TabStripHost) as FrameworkElement;
        var origin = strip.TranslatePoint(new Point(0, 0), this);
        var bounds = new Rect(origin.X, origin.Y, strip.ActualWidth, strip.ActualHeight);
        bounds.Inflate(12, 12);
        return bounds;
    }

    private void EndTabTear()
    {
        _tearArmed = false;
        _tearDragging = false;
        _tearTab = null;
        if (Mouse.Captured == this) Mouse.Capture(null);
    }

    private void DetachTab(BrowserTab tab)
    {
        var url = tab.WebView?.CoreWebView2?.Source;
        if (string.IsNullOrWhiteSpace(url)) url = tab.Url;
        if (string.IsNullOrWhiteSpace(url)) return;
        var environment = tab.WebView?.CoreWebView2?.Environment ?? _publicEnv;
        var position = PointToScreen(Mouse.GetPosition(this));
        if (PresentationSource.FromVisual(this)?.CompositionTarget is { } target)
        {
            position = target.TransformFromDevice.Transform(position);
        }
        var work = SystemParameters.WorkArea;
        // Slightly smaller than the work area so the torn-off window is clearly a second
        // window instead of covering the original one edge to edge.
        var width = Math.Min(ActualWidth, work.Width * 0.85);
        var height = Math.Min(ActualHeight, work.Height * 0.85);
        var window = new MainWindow(_profile, _rules, _theme, null, url, environment, tab.IsPrivate)
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Width = width,
            Height = height,
            Left = Math.Clamp(position.X - 160, work.Left, work.Right - width),
            Top = Math.Clamp(position.Y - 18, work.Top, work.Bottom - height)
        };
        window.Show();
        CloseTab(tab);
        StatusText.Text = "Página aberta em uma nova janela.";
    }

    private void TabMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        var tab = (menu.PlacementTarget as FrameworkElement)?.DataContext as BrowserTab
                  ?? menu.DataContext as BrowserTab;
        foreach (var item in menu.Items.OfType<MenuItem>())
        {
            switch (item.Tag as string)
            {
                case "split":
                    item.IsEnabled = tab != null
                                     && !ReferenceEquals(tab, _tabs.Active)
                                     && !ReferenceEquals(tab, _splitTab);
                    break;
                case "unsplit":
                    item.IsEnabled = tab != null
                                     && (ReferenceEquals(tab, _splitTab) || ReferenceEquals(tab, _splitPrimary));
                    break;
                case "detach":
                    item.IsEnabled = tab != null && !ReferenceEquals(tab, _splitTab);
                    break;
            }
        }
    }

    private void TabMenuClose_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is BrowserTab tab) CloseTab(tab);
    }

    private void TabMenuDetach_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is BrowserTab tab) DetachTab(tab);
    }

    private void TabSplit_Click(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is BrowserTab tab) _ = SplitTabIntoPaneAsync(tab);
    }

    private void TabUnsplit_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab == null) return;
        CloseSplit();
        StatusText.Text = "Divisão desfeita.";
    }

    private async Task SplitTabIntoPaneAsync(BrowserTab tab)
    {
        if (_splitTab != null) CloseSplit();
        var primary = _tabs.Active;
        if (primary == null || ReferenceEquals(primary, tab)) return;

        _splitPrimary = primary;
        _splitTab = tab;
        tab.PropertyChanged += SplitTab_PropertyChanged;

        var total = WebPanes.ActualWidth > 0 ? WebPanes.ActualWidth : ActualWidth;
        SplitDividerColumn.Width = new GridLength(5);
        SplitPaneColumn.Width = new GridLength(Math.Clamp(total * 0.45, 280, Math.Max(280, total - 320)));
        UpdateSplitPaneVisibility();

        if (tab.WebView == null) await EnsureWebViewAsync(tab);
        if (!ReferenceEquals(_splitTab, tab)) return;
        if (tab.WebView is { } view)
        {
            AdoptView(view, SplitPaneHost);
            UpdateWebVisibility();
            view.Focus();
        }
        StatusText.Text = "Tela dividida: duas páginas lado a lado. Botão direito na aba para desfazer a divisão.";
    }

    private void SplitTab_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BrowserTab.Title) or nameof(BrowserTab.DisplayTitle))
        {
            SplitTitle.Text = _splitTab?.DisplayTitle ?? "";
        }
    }

    private void UpdateSplitPaneVisibility()
    {
        if (_splitTab == null)
        {
            SplitDividerColumn.Width = new GridLength(0);
            SplitPaneColumn.Width = new GridLength(0);
            SplitDivider.Visibility = Visibility.Collapsed;
            SplitPane.Visibility = Visibility.Collapsed;
            UpdateWebVisibility();
            return;
        }
        // The pair keeps its state while another tab is viewed; the pane simply steps aside.
        var pairActive = ReferenceEquals(_tabs.Active, _splitTab) || ReferenceEquals(_tabs.Active, _splitPrimary);
        if (pairActive)
        {
            if (SplitPaneColumn.Width.Value <= 0)
            {
                var total = WebPanes.ActualWidth > 0 ? WebPanes.ActualWidth : ActualWidth;
                SplitPaneColumn.Width = new GridLength(Math.Clamp(total * 0.45, 280, Math.Max(280, total - 320)));
            }
            SplitDividerColumn.Width = new GridLength(5);
            SplitDivider.Visibility = Visibility.Visible;
            SplitPane.Visibility = Visibility.Visible;
            SplitTitle.Text = _splitTab.DisplayTitle;
        }
        else
        {
            SplitDividerColumn.Width = new GridLength(0);
            SplitPaneColumn.Width = new GridLength(0);
            SplitDivider.Visibility = Visibility.Collapsed;
            SplitPane.Visibility = Visibility.Collapsed;
        }
        UpdateWebVisibility();
    }

    private void CloseSplit(bool returnView = true)
    {
        var split = _splitTab;
        if (split == null) return;
        split.PropertyChanged -= SplitTab_PropertyChanged;
        if (returnView && split.WebView is { } view) AdoptView(view, WebHost);
        _splitTab = null;
        _splitPrimary = null;
        SplitDividerColumn.Width = new GridLength(0);
        SplitPaneColumn.Width = new GridLength(0);
        SplitDivider.Visibility = Visibility.Collapsed;
        SplitPane.Visibility = Visibility.Collapsed;
        UpdateWebVisibility();
    }

    private void SplitClose_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab == null) return;
        CloseSplit();
        StatusText.Text = "Divisão desfeita.";
    }

    private void SplitDetach_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab is not { } tab) return;
        DetachTab(tab);
    }

    private void SplitSwap_Click(object sender, RoutedEventArgs e)
    {
        if (_splitTab is not { } left || _splitPrimary is not { } right) return;
        if (left.WebView is { } leftView) AdoptView(leftView, WebHost);
        if (right.WebView is { } rightView) AdoptView(rightView, SplitPaneHost);
        left.PropertyChanged -= SplitTab_PropertyChanged;
        right.PropertyChanged += SplitTab_PropertyChanged;
        _splitTab = right;
        _splitPrimary = left;
        SplitTitle.Text = _splitTab.DisplayTitle;
        _tabs.Select(left);
    }

    private void TabStrip_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is not ScrollViewer viewer) return;
        viewer.ScrollToHorizontalOffset(viewer.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    private void BringTabIntoView(BrowserTab tab)
    {
        if (TabStrip.Visibility != Visibility.Visible) return;
        if (TabStrip.ItemContainerGenerator.ContainerFromItem(tab) is FrameworkElement container)
        {
            container.BringIntoView();
        }
    }

    private void TabRoot_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || !_profile.Settings.MiddleClickClosesTabs) return;
        if (sender is FrameworkElement { DataContext: BrowserTab tab })
        {
            CloseTab(tab);
            e.Handled = true;
        }
    }

    private void TabClose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: BrowserTab tab }) CloseTab(tab);
    }

    private void NewTab_Click(object sender, RoutedEventArgs e)
    {
        _ = NewTabAsync(NewTabUrl, false);
        FocusAddress(selectAll: true);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "\uE923" : "\uE922";
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && HistoryPage.Visibility == Visibility.Visible)
        {
            CloseHistoryPage();
            e.Handled = true;
            return;
        }
        if (TryShortcut(e.Key)) e.Handled = true;
        else if (e.Key == Key.F5)
        {
            ReloadActive();
            e.Handled = true;
        }
        else if (e.Key == Key.F11)
        {
            ToggleWindowFullscreen();
            e.Handled = true;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        var core = _tabs.Active?.WebView?.CoreWebView2;
        if (core?.CanGoBack == true) core.GoBack();
    }

    private void Forward_Click(object sender, RoutedEventArgs e)
    {
        var core = _tabs.Active?.WebView?.CoreWebView2;
        if (core?.CanGoForward == true) core.GoForward();
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => ReloadActive();

    private void Home_Click(object sender, RoutedEventArgs e) => NavigateAddress(NewTabUrl);

    private void AddressInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            NavigateAddress(AddressInput.Text);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            AddressInput.Text = DisplayAddress(_tabs.Active?.Url);
            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }

    private void AddressInput_GotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        Dispatcher.InvokeAsync(() => AddressInput.SelectAll(), DispatcherPriority.Background);
    }

    private void Bookmark_Click(object sender, RoutedEventArgs e) => ToggleBookmark();

    private void ShieldButton_Click(object sender, RoutedEventArgs e)
    {
        var tab = _tabs.Active;
        var host = tab?.HostKey;
        if (string.IsNullOrEmpty(host) || IsInternal(tab?.Url))
        {
            StatusText.Text = "Abra um site para ajustar o escudo.";
            return;
        }
        var enabled = _profile.IsShieldEnabled(host);
        _profile.SetShield(host, !enabled);
        UpdateShieldUi();
        StatusText.Text = enabled
            ? $"Escudo desativado para {host}."
            : $"Escudo ativado para {host}.";
        if (enabled) tab!.BlockedCount = 0;
        ReloadActive();
    }

    private void Menu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: { } menu } button)
        {
            MenuVerticalTabs.IsChecked = _profile.Settings.VerticalTabs;
            MenuZoomItem.Header = $"Zoom \u2014 {_profile.Settings.ZoomPercent}%";
            menu.PlacementTarget = button;
            menu.Placement = PlacementMode.Custom;
            menu.CustomPopupPlacementCallback = (popupSize, targetSize, _) =>
                new[]
                {
                    new CustomPopupPlacement(
                        new Point(targetSize.Width - popupSize.Width, targetSize.Height + 2),
                        PopupPrimaryAxis.Horizontal)
                };
            menu.IsOpen = true;
        }
    }

    private static readonly int[] ZoomLevels =
        { 25, 33, 50, 67, 75, 80, 90, 100, 110, 125, 150, 175, 200, 250, 300, 400, 500 };

    private void ZoomStep(int direction)
    {
        var current = _profile.Settings.ZoomPercent;
        var target = direction > 0
            ? ZoomLevels.FirstOrDefault(z => z > current)
            : ZoomLevels.LastOrDefault(z => z < current);
        if (target == 0) target = direction > 0 ? ZoomLevels[^1] : ZoomLevels[0];
        SetZoom(target);
    }

    private void SetZoom(int percent)
    {
        percent = Math.Clamp(percent, 25, 500);
        _profile.Settings.ZoomPercent = percent;
        _profile.Save();
        ApplyZoom();
        StatusText.Text = $"Zoom: {percent}%";
    }

    private void ApplyZoom()
    {
        var factor = Math.Clamp(_profile.Settings.ZoomPercent / 100.0, 0.25, 5.0);
        foreach (var tab in _tabs.Tabs)
        {
            if (tab.WebView is not { } view) continue;
            try { view.ZoomFactor = factor; }
            catch (InvalidOperationException) { }
        }
    }

    private void MenuZoomIn_Click(object sender, RoutedEventArgs e) => ZoomStep(1);

    private void MenuZoomOut_Click(object sender, RoutedEventArgs e) => ZoomStep(-1);

    private void MenuZoomReset_Click(object sender, RoutedEventArgs e) => SetZoom(100);

    private void MenuNewWindow_Click(object sender, RoutedEventArgs e)
    {
        var process = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(process)) return;
        try
        {
            Process.Start(new ProcessStartInfo(process) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            StatusText.Text = "Não foi possível abrir outra janela.";
        }
    }

    private void MenuProfiles_Click(object sender, RoutedEventArgs e) =>
        DeferSettings(SettingsSection.Profiles);

    private void ProfileButton_Click(object sender, RoutedEventArgs e)
    {
        ProfileMenu.PlacementTarget = ProfileButton;
        ProfileMenu.Placement = PlacementMode.Bottom;
        ProfileMenu.IsOpen = true;
        if (_tabs.Active?.WebView?.CoreWebView2 is { } core)
            _ = RefreshGoogleAccountAsync(core, force: true);
    }

    private void ProfileGoogleSignIn_Click(object sender, RoutedEventArgs e) =>
        _ = NewTabAsync("https://accounts.google.com/", false);

    private void ProfileGoogleAccount_Click(object sender, RoutedEventArgs e) =>
        _ = NewTabAsync("https://myaccount.google.com/", false);

    private static readonly string[] GoogleSessionCookies =
    {
        "SID", "HSID", "SSID", "APISID", "SAPISID",
        "__Secure-1PSID", "__Secure-3PSID", "__Secure-1PSIDTS", "__Secure-3PSIDTS"
    };

    private async Task RefreshGoogleAccountAsync(CoreWebView2 core, bool force = false)
    {
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync("https://accounts.google.com");
            var signedIn = cookies.Any(c =>
                GoogleSessionCookies.Contains(c.Name, StringComparer.Ordinal)
                && !string.IsNullOrEmpty(c.Value));
            if (!force && signedIn == _googleSignedIn) return;
            _googleSignedIn = signedIn;
            ProfileBadgeText.Text = signedIn ? "G" : "V";
            ProfileGoogleSignInItem.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
            ProfileGoogleAccountItem.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
            ProfileHeaderItem.Header = signedIn
                ? "Conta Google conectada"
                : "Perfil do Velar";
            ProfileButton.ToolTip = signedIn
                ? "Conta Google conectada neste perfil"
                : "Entrar com o Google neste perfil";
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // Without a live WebView2 the badge keeps its previous state.
        }
    }

    private async void MenuImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var core = _tabs.Active?.WebView?.CoreWebView2;
        var result = await BrowserProfileImporter.RunAsync(_profile, core, force: true);
        StatusText.Text = result;
        BookmarksBarList.Items.Refresh();
        BookmarksList.Items.Refresh();
        _ = BackfillBookmarkIconsAsync();
    }

    private void TabMode_Click(object sender, RoutedEventArgs e)
    {
        _profile.Settings.VerticalTabs = !_profile.Settings.VerticalTabs;
        if (_profile.Settings.VerticalTabs) _profile.Settings.TabRailCollapsed = false;
        _profile.Save();
        ApplyTabLayout();
        StatusText.Text = _profile.Settings.VerticalTabs
            ? "Abas laterais ativadas."
            : "Abas no topo ativadas.";
    }

    private void TabRailToggle_Click(object sender, RoutedEventArgs e)
    {
        if (!_profile.Settings.VerticalTabs)
        {
            _profile.Settings.VerticalTabs = true;
            _profile.Settings.TabRailCollapsed = false;
        }
        else
        {
            _profile.Settings.TabRailCollapsed = !_profile.Settings.TabRailCollapsed;
        }
        _profile.Save();
        ApplyTabLayout();
        StatusText.Text = _profile.Settings.TabRailCollapsed
            ? "Barra de abas solta. Use o botão de abas para prender de novo."
            : "Barra de abas presa.";
    }

    private void MenuVerticalTabs_Click(object sender, RoutedEventArgs e)
    {
        _profile.Settings.VerticalTabs = MenuVerticalTabs.IsChecked;
        if (_profile.Settings.VerticalTabs) _profile.Settings.TabRailCollapsed = false;
        _profile.Save();
        ApplyTabLayout();
    }

    private void MenuImportBookmarks_Click(object sender, RoutedEventArgs e) =>
        DeferSettings(SettingsSection.Bookmarks);

    private void MenuExtensions_Click(object sender, RoutedEventArgs e) =>
        DeferSettings(SettingsSection.Extensions);

    private void MenuNewTab_Click(object sender, RoutedEventArgs e)
    {
        _ = NewTabAsync(NewTabUrl, false);
        FocusAddress(selectAll: true);
    }

    private void MenuNewPrivateTab_Click(object sender, RoutedEventArgs e) => _ = NewTabAsync(NewTabUrl, true);

    private void MenuHistory_Click(object sender, RoutedEventArgs e) => OpenHistoryPage();

    private void OpenHistoryPage()
    {
        PanelHost.Visibility = Visibility.Collapsed;
        WebHost.Visibility = Visibility.Collapsed;
        HistoryPage.Visibility = Visibility.Visible;
        HistoryPageSearch.Text = "";
        RenderHistoryPage();
        HistoryPageSearch.Focus();
    }

    private void CloseHistoryPage()
    {
        HistoryPage.Visibility = Visibility.Collapsed;
        WebHost.Visibility = Visibility.Visible;
        UpdateWebVisibility();
    }

    private void CloseHistoryPage_Click(object sender, RoutedEventArgs e) => CloseHistoryPage();

    private void HistoryPageSearch_TextChanged(object sender, TextChangedEventArgs e) => RenderHistoryPage();

    private async void HistoryPageClear_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ClearDataWindow(_profile) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Request is not { } request) return;
        var ok = await ClearBrowsingDataAsync(request);
        StatusText.Text = ok ? "Dados de navegação excluídos." : "Não foi possível excluir os dados.";
        RenderHistoryPage();
    }

    private void RenderHistoryPage()
    {
        HistoryPageGroups.Children.Clear();
        var filter = HistoryPageSearch.Text.Trim();
        IEnumerable<HistoryEntry> entries = _profile.History.OrderByDescending(h => h.VisitedAt);
        if (filter.Length > 0)
        {
            entries = entries.Where(h =>
                h.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
                h.Url.Contains(filter, StringComparison.OrdinalIgnoreCase));
        }
        var groups = entries.GroupBy(h => h.VisitedAt.Date)
            .OrderByDescending(g => g.Key)
            .ToList();
        if (groups.Count == 0)
        {
            HistoryPageGroups.Children.Add(new TextBlock
            {
                Text = filter.Length > 0
                    ? "Nenhuma página encontrada para essa pesquisa."
                    : "Ainda não há páginas no histórico.",
                Style = (Style)FindResource("RowHint"),
                Margin = new Thickness(4, 18, 0, 0)
            });
            return;
        }
        foreach (var group in groups)
        {
            HistoryPageGroups.Children.Add(new TextBlock
            {
                Text = HistoryDayLabel(group.Key),
                FontSize = 12.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(4, 10, 0, 8)
            });
            var list = new StackPanel();
            foreach (var entry in group) list.Children.Add(BuildHistoryRow(entry));
            HistoryPageGroups.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = (Brush)FindResource("PanelBg"),
                BorderBrush = (Brush)FindResource("Border"),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4),
                Margin = new Thickness(0, 0, 0, 8),
                Child = list
            });
        }
    }

    private static string HistoryDayLabel(DateTime day)
    {
        var today = DateTime.Today;
        var prefix = day == today ? "Hoje" : day == today.AddDays(-1) ? "Ontem" : "";
        var longDate = day.ToString("dddd, d 'de' MMMM 'de' yyyy", CultureInfo.GetCultureInfo("pt-BR"));
        return prefix.Length > 0 ? $"{prefix} - {longDate}" : longDate;
    }

    private UIElement BuildHistoryRow(HistoryEntry entry)
    {
        var host = UrlResolver.HostKey(entry.Url);
        if (string.IsNullOrEmpty(host) && Uri.TryCreate(entry.Url, UriKind.Absolute, out var uri))
            host = uri.Host;
        var initial = (host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host)
            switch
            {
                { Length: > 0 } text => text[..1].ToUpperInvariant(),
                _ => "?"
            };

        var row = new Border
        {
            CornerRadius = new CornerRadius(7),
            Padding = new Thickness(8, 0, 2, 0),
            Background = Brushes.Transparent
        };
        var grid = new Grid { Height = 40 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(52) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        grid.Children.Add(new TextBlock
        {
            Text = entry.VisitedAt.ToString("HH:mm"),
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextSecondary"),
            VerticalAlignment = VerticalAlignment.Center
        });

        var tile = new Border
        {
            Width = 16,
            Height = 16,
            CornerRadius = new CornerRadius(4),
            Background = (Brush)FindResource("AccentSoft"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0, 10, 0),
            Child = new TextBlock
            {
                Text = initial,
                FontSize = 9,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("AccentText"),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        Grid.SetColumn(tile, 1);
        grid.Children.Add(tile);

        var title = new TextBlock
        {
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 8, 0)
        };
        title.Inlines.Add(new Run(string.IsNullOrWhiteSpace(entry.Title) ? entry.Url : entry.Title)
        {
            FontSize = 13,
            Foreground = (Brush)FindResource("TextPrimary")
        });
        title.Inlines.Add(new Run("  " + host)
        {
            FontSize = 11.5,
            Foreground = (Brush)FindResource("TextSecondary")
        });
        Grid.SetColumn(title, 2);
        grid.Children.Add(title);

        if (_profile.IsBookmarked(entry.Url))
        {
            var star = new Button
            {
                Content = "\uE735",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 11,
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                Style = (Style)FindResource("IconButton"),
                Foreground = (Brush)FindResource("Accent"),
                Tag = entry,
                ToolTip = "Remover dos favoritos"
            };
            star.Click += HistoryPageStar_Click;
            Grid.SetColumn(star, 3);
            grid.Children.Add(star);
        }

        var menu = new Button
        {
            Content = "\uE712",
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 11,
            Width = 26,
            Height = 26,
            Padding = new Thickness(0),
            Style = (Style)FindResource("IconButton"),
            Foreground = (Brush)FindResource("TextSecondary"),
            Tag = entry,
            ToolTip = "Mais ações"
        };
        menu.Click += HistoryPageMenu_Click;
        Grid.SetColumn(menu, 4);
        grid.Children.Add(menu);

        row.Child = grid;
        row.MouseEnter += (_, _) => row.Background = (Brush)FindResource("ControlHover");
        row.MouseLeave += (_, _) => row.Background = Brushes.Transparent;
        row.MouseLeftButtonDown += (_, args) =>
        {
            if (args.ClickCount != 2) return;
            args.Handled = true;
            OpenHistoryEntry(entry);
        };
        return row;
    }

    private void OpenHistoryEntry(HistoryEntry entry)
    {
        CloseHistoryPage();
        var core = _tabs.Active?.WebView?.CoreWebView2;
        if (core is null)
        {
            _ = NewTabAsync(entry.Url, false);
            return;
        }
        try
        {
            core.Navigate(entry.Url);
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = "Não foi possível abrir esta página.";
        }
    }

    private void HistoryPageStar_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HistoryEntry entry }) return;
        var bookmark = _profile.Bookmarks.FirstOrDefault(b =>
            string.Equals(b.Url, entry.Url, StringComparison.OrdinalIgnoreCase));
        if (bookmark is null) _profile.AddBookmark(entry.Url, entry.Title);
        else _profile.RemoveBookmark(bookmark.Id);
        UpdateBookmarkButton();
        RenderHistoryPage();
    }

    private void HistoryPageMenu_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HistoryEntry entry } button) return;
        var menu = new ContextMenu();
        var open = new MenuItem { Header = "Abrir em nova aba" };
        open.Click += (_, _) => _ = NewTabAsync(entry.Url, false);
        var copy = new MenuItem { Header = "Copiar link" };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(entry.Url);
                StatusText.Text = "Link copiado.";
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
                                           or InvalidOperationException)
            {
                StatusText.Text = "Não foi possível copiar o link.";
            }
        };
        var remove = new MenuItem { Header = "Remover do histórico" };
        remove.Click += (_, _) =>
        {
            _profile.RemoveHistory(entry.Id);
            HistoryList.Items.Refresh();
            RenderHistoryPage();
        };
        menu.Items.Add(open);
        menu.Items.Add(copy);
        menu.Items.Add(remove);
        menu.PlacementTarget = button;
        menu.IsOpen = true;
    }

    private void MenuBookmarks_Click(object sender, RoutedEventArgs e) => ShowPanel(PanelKind.Bookmarks);

    private void MenuDownloads_Click(object sender, RoutedEventArgs e) => ShowPanel(PanelKind.Downloads);

    private async void MenuClearData_Click(object sender, RoutedEventArgs e) => await OpenClearDataAsync();

    private async Task OpenClearDataAsync()
    {
        var dialog = new ClearDataWindow(_profile) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Request is not { } request) return;
        if (await ClearBrowsingDataAsync(request))
        {
            StatusText.Text = "Dados de navegação excluídos.";
        }
    }

    private void OfferCredentialSave(BrowserTab tab, CoreWebView2 core, JsonElement root)
    {
        if (tab.IsPrivate || !_profile.Settings.SavePasswords) return;
        var pageUrl = core.Source ?? tab.Url ?? "";
        if (IsInternal(pageUrl)) return;
        var host = UrlResolver.HostKey(pageUrl);
        var username = ReadString(root, "username");
        var password = ReadString(root, "password");
        if (host.Length == 0 || username.Length == 0 || password.Length == 0) return;
        if (_passwords.FindForHost(host) is { } existing &&
            existing.Username == username && existing.Password == password) return;
        _pendingCredential = new PendingCredential(host, username, password);
        PasswordSaveHint.Text = $"Salvar senha de {username} em {host}?";
        PasswordSaveBar.Visibility = Visibility.Visible;
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private void HidePasswordSaveBar()
    {
        _pendingCredential = null;
        PasswordSaveBar.Visibility = Visibility.Collapsed;
    }

    private void PasswordSave_Click(object sender, RoutedEventArgs e)
    {
        if (_pendingCredential is not { } pending) return;
        _passwords.Set(pending.Host, pending.Username, pending.Password);
        HidePasswordSaveBar();
        StatusText.Text = "Senha salva para " + pending.Host + ".";
    }

    private void PasswordSaveDismiss_Click(object sender, RoutedEventArgs e) => HidePasswordSaveBar();

    // Saved credentials only reach a page through the context menu item, so a site can
    // never get a login prefilled without the person asking for it.
    private async void FillSavedPasswordAsync(CoreWebView2 core, SavedPassword saved)
    {
        try
        {
            await core.ExecuteScriptAsync(
                "window.__velarFill && window.__velarFill(" +
                JsonSerializer.Serialize(saved.Username) + "," +
                JsonSerializer.Serialize(saved.Password) + ");");
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException
                                       or ObjectDisposedException)
        {
            StatusText.Text = "Não há formulário de senha nesta página.";
        }
    }

    private async Task<bool> ClearBrowsingDataAsync(ClearDataRequest request)
    {
        var core = _tabs.Tabs.Select(t => t.WebView?.CoreWebView2).FirstOrDefault(c => c != null);
        if (core == null)
        {
            StatusText.Text = "O navegador ainda não iniciou.";
            return false;
        }
        try
        {
            var kinds = request.ToWebViewKinds();
            if (kinds != default)
            {
                if (request.Start is { } start)
                {
                    await core.Profile.ClearBrowsingDataAsync(kinds, start, request.End);
                }
                else
                {
                    await core.Profile.ClearBrowsingDataAsync(kinds);
                }
            }
            if (request.Has(ClearDataKinds.History))
            {
                _profile.ClearHistory(request.Start);
                HistoryList.Items.Refresh();
            }
            if (request.Has(ClearDataKinds.Passwords))
            {
                _passwords.ClearSince(request.Start);
            }
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException)
        {
            StatusText.Text = "Falha ao excluir dados: " + ex.Message;
            return false;
        }
    }

    private void MenuPasswords_Click(object sender, RoutedEventArgs e) =>
        DeferSettings(SettingsSection.Data);

    private void MenuTranslate_Click(object sender, RoutedEventArgs e) =>
        TranslateActiveTab(_profile.Settings.TranslateTarget);

    private static readonly (string Code, string Name)[] TranslateTargets =
    {
        ("pt", "Português"),
        ("en", "Inglês"),
        ("es", "Espanhol"),
        ("fr", "Francês"),
        ("de", "Alemão"),
        ("it", "Italiano"),
        ("ja", "Japonês"),
        ("zh-CN", "Chinês"),
        ("ru", "Russo"),
        ("ar", "Árabe")
    };

    private static string LanguageCode(string lang)
    {
        var dash = lang.IndexOf('-');
        return (dash > 0 ? lang[..dash] : lang).ToLowerInvariant();
    }

    private static string LanguageName(string code) => LanguageCode(code) switch
    {
        "pt" => "português",
        "en" => "inglês",
        "es" => "espanhol",
        "fr" => "francês",
        "de" => "alemão",
        "it" => "italiano",
        "ja" => "japonês",
        "zh" => "chinês",
        "ru" => "russo",
        "ar" => "árabe",
        "ko" => "coreano",
        "nl" => "holandês",
        "pl" => "polonês",
        "tr" => "turco",
        "hi" => "híndi",
        _ => LanguageCode(code).ToUpperInvariant()
    };

    private void OfferTranslation(BrowserTab tab, CoreWebView2 core, string lang)
    {
        if (lang.Length == 0) return;
        var url = core.Source ?? tab.Url ?? "";
        if (IsInternal(url) || tab.TranslatedTo != null) return;
        tab.DetectedLang = lang;
        if (ReferenceEquals(_tabs.Active, tab)) RefreshTranslateBar();
    }

    private void RefreshTranslateBar()
    {
        TranslateBar.Visibility = Visibility.Collapsed;
        TranslateNowButton.IsEnabled = true;
        if (_tabs.Active is not { } tab) return;
        if (tab.TranslatedTo is { } translated)
        {
            if (tab.TranslateDismissed) return;
            TranslateTitle.Text = "Página traduzida";
            TranslateHint.Text = $"Traduzido para {LanguageName(translated)}. O endereço e o login do site continuam os mesmos.";
            TranslateNowButton.Content = "Mostrar original";
            TranslateBar.Visibility = Visibility.Visible;
            return;
        }
        TranslateTitle.Text = "Traduzir esta página?";
        if (tab.DetectedLang is not { } lang || tab.TranslateDismissed) return;
        var primary = LanguageCode(lang);
        if (primary.Length == 0 || primary == "pt") return;
        var host = UrlResolver.HostKey(tab.Url);
        if (_profile.Settings.NeverTranslateSites.Contains(host, StringComparer.OrdinalIgnoreCase)) return;
        if (_profile.Settings.NeverTranslateLangs.Contains(primary, StringComparer.OrdinalIgnoreCase)) return;
        var target = LanguageName(_profile.Settings.TranslateTarget);
        TranslateHint.Text = $"Página em {LanguageName(primary)}. Traduza para {target}.";
        TranslateNowButton.Content = "Traduzir para " + target;
        TranslateBar.Visibility = Visibility.Visible;
    }

    private void TranslateActiveTab(string target)
    {
        if (_tabs.Active is not { } tab || tab.WebView?.CoreWebView2 is not { } core) return;
        if (!TranslateService.Supports(core.Source ?? tab.Url))
        {
            StatusText.Text = "Não foi possível traduzir esta página.";
            return;
        }
        TranslateBar.Visibility = Visibility.Collapsed;
        _ = StartTranslationAsync(tab, core, target);
    }

    private void TranslateNow_Click(object sender, RoutedEventArgs e)
    {
        if (_tabs.Active is not { } tab) return;
        if (tab.TranslatedTo != null)
        {
            if (tab.WebView?.CoreWebView2 is { } core) _ = RestoreTranslationAsync(tab, core);
            return;
        }
        TranslateActiveTab(_profile.Settings.TranslateTarget);
    }

    private void TranslateDismiss_Click(object sender, RoutedEventArgs e)
    {
        // Hiding the bar keeps the translation; the page is still translated, like Brave.
        if (_tabs.Active is { } tab) tab.TranslateDismissed = true;
        TranslateBar.Visibility = Visibility.Collapsed;
    }

    private void TranslateNeverSite_Click(object sender, RoutedEventArgs e)
    {
        TranslateBar.Visibility = Visibility.Collapsed;
        if (_tabs.Active is not { } tab) return;
        if (tab.TranslatedTo != null && tab.WebView?.CoreWebView2 is { } core)
        {
            _ = RestoreTranslationAsync(tab, core);
        }
        var host = UrlResolver.HostKey(tab.Url);
        if (host.Length > 0 &&
            !_profile.Settings.NeverTranslateSites.Contains(host, StringComparer.OrdinalIgnoreCase))
        {
            _profile.Settings.NeverTranslateSites.Add(host);
            _profile.Save();
        }
        tab.TranslateDismissed = true;
        if (host.Length > 0) StatusText.Text = "O Velar não vai mais traduzir " + host + ".";
    }

    private void NeverTranslateLanguage(string primary)
    {
        TranslateBar.Visibility = Visibility.Collapsed;
        if (primary.Length == 0) return;
        if (!_profile.Settings.NeverTranslateLangs.Contains(primary, StringComparer.OrdinalIgnoreCase))
        {
            _profile.Settings.NeverTranslateLangs.Add(primary);
            _profile.Save();
        }
        if (_tabs.Active is { } tab) tab.TranslateDismissed = true;
        StatusText.Text = "O Velar não vai mais oferecer tradução de páginas em "
                          + LanguageName(primary) + ".";
    }

    private void TranslateMenu_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        if (_tabs.Active is { TranslatedTo: not null } translatedTab)
        {
            var original = new MenuItem { Header = "Mostrar página original" };
            original.Click += (_, _) =>
            {
                if (translatedTab.WebView?.CoreWebView2 is { } core)
                    _ = RestoreTranslationAsync(translatedTab, core);
            };
            menu.Items.Add(original);
            menu.Items.Add(new Separator());
        }
        var choose = new MenuItem { Header = "Escolher outro idioma" };
        foreach (var (code, name) in TranslateTargets)
        {
            var item = new MenuItem { Header = name, IsChecked = code == _profile.Settings.TranslateTarget };
            item.Click += (_, _) =>
            {
                _profile.Settings.TranslateTarget = code;
                _profile.Save();
                TranslateActiveTab(code);
            };
            choose.Items.Add(item);
        }
        menu.Items.Add(choose);
        menu.Items.Add(new Separator());

        var primary = _tabs.Active?.DetectedLang is { } detected ? LanguageCode(detected) : "";
        var neverLang = new MenuItem
        {
            Header = primary.Length == 0
                ? "Nunca traduzir este idioma"
                : "Nunca traduzir do " + LanguageName(primary)
        };
        neverLang.Click += (_, _) => NeverTranslateLanguage(primary);
        menu.Items.Add(neverLang);

        var neverSite = new MenuItem { Header = "Nunca traduzir este site" };
        neverSite.Click += (_, _) => TranslateNeverSite_Click(this, new RoutedEventArgs());
        menu.Items.Add(neverSite);

        var wrongLanguage = new MenuItem
        {
            Header = primary.Length == 0
                ? "A página não está nesse idioma"
                : "A página não está em " + LanguageName(primary)
        };
        wrongLanguage.Click += (_, _) =>
        {
            if (_tabs.Active is { } tab) tab.TranslateDismissed = true;
            TranslateBar.Visibility = Visibility.Collapsed;
        };
        menu.Items.Add(wrongLanguage);

        menu.PlacementTarget = sender as UIElement;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void MenuSettings_Click(object sender, RoutedEventArgs e) =>
        DeferSettings(SettingsSection.Appearance);

    private void DeferSettings(SettingsSection section) =>
        _ = Dispatcher.BeginInvoke(new Action(() => OpenSettings(section)));

    private void MenuAbout_Click(object sender, RoutedEventArgs e) =>
        DeferSettings(SettingsSection.About);

    private void ClosePanel_Click(object sender, RoutedEventArgs e) => PanelHost.Visibility = Visibility.Collapsed;

    private void HistoryFilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _historyFilter = HistoryFilterBox.Text.Trim();
        HistoryList.Items.Refresh();
    }

    private void BookmarkFilterBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _bookmarkFilter = BookmarkFilterBox.Text.Trim();
        BookmarksList.Items.Refresh();
    }

    private void HistoryList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (HistoryList.SelectedItem is HistoryEntry entry) NavigateAddress(entry.Url);
    }

    private void BookmarksList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (BookmarksList.SelectedItem is Bookmark bookmark) NavigateAddress(bookmark.Url);
    }

    private void HistoryRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: HistoryEntry entry })
        {
            _profile.RemoveHistory(entry.Id);
            HistoryList.Items.Refresh();
        }
    }

    private void BookmarkRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: Bookmark bookmark })
        {
            _profile.RemoveBookmark(bookmark.Id);
            BookmarksList.Items.Refresh();
            UpdateBookmarkButton();
            PushNewTabConfig();
        }
    }

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_profile.History.Count == 0) return;
        var answer = MessageBox.Show(this, "Apagar todo o histórico?", "Velar Browser",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        _profile.ClearHistory();
        HistoryList.Items.Refresh();
    }

    private void DownloadCancel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: DownloadItem item }) item.Cancel();
    }

    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_clearOnExitDone)
        {
            var clear = _profile.Settings;
            if (clear.ClearOnExit && clear.ClearOnExitKinds != ClearDataKinds.None)
            {
                e.Cancel = true;
                _clearOnExitDone = true;
                try
                {
                    var (start, end) = ClearDataRanges.Resolve(clear.ClearOnExitRange, DateTime.Now);
                    await ClearBrowsingDataAsync(new ClearDataRequest
                    {
                        Kinds = clear.ClearOnExitKinds,
                        Start = start,
                        End = end
                    });
                }
                catch (Exception ex)
                {
                    CrashLog.Write("Limpeza ao sair", ex);
                }
                Close();
                return;
            }
            _clearOnExitDone = true;
        }
        _closing = true;
        if (_isPrimaryWindow)
        {
            SaveWindowBounds();
            try
            {
                var restorable = _tabs.Tabs
                    .Where(t => !t.IsPrivate && IsRestorable(t.Url))
                    .ToList();
                var activeIndex = restorable.FindIndex(t => ReferenceEquals(t, _tabs.Active));
                _profile.SaveSession(restorable.Select(t => t.Url!), activeIndex);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The closing path never blocks the window from going away.
            }
        }
        _memoryTimer.Stop();
        _hibernateTimer.Stop();
        foreach (var tab in _tabs.Tabs)
        {
            var view = tab.WebView;
            tab.WebView = null;
            if (view == null) continue;
            RemoveViewHost(view);
            try { view.Dispose(); } catch { }
        }
        try { _profile.Save(); } catch { }
        _privateEnv?.Dispose();
        if (!_windowCounted)
        {
            _windowCounted = true;
            // The theme owns a system-preference subscription shared by every window.
            if (Interlocked.Decrement(ref _openWindows) == 0) _theme.Dispose();
        }
    }

    private void RestoreWindowBounds()
    {
        if (!_isPrimaryWindow) return;
        var s = _profile.Settings;
        if (!s.WindowBoundsSaved || s.WindowWidth < 640 || s.WindowHeight < 420) return;
        WindowStartupLocation = WindowStartupLocation.Manual;
        var work = SystemParameters.WorkArea;
        Width = Math.Min(s.WindowWidth, work.Width);
        Height = Math.Min(s.WindowHeight, work.Height);
        // A saved position on a monitor that is gone would leave the window invisible;
        // fall back to centering on the primary screen.
        var visible = new Rect(s.WindowLeft, s.WindowTop, Width, Height);
        visible.Intersect(work);
        if (visible.Width < 160 || visible.Height < 120)
        {
            Left = work.Left + (work.Width - Width) / 2;
            Top = work.Top + (work.Height - Height) / 2;
        }
        else
        {
            Left = s.WindowLeft;
            Top = s.WindowTop;
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void SaveWindowBounds()
    {
        var bounds = WindowState == WindowState.Normal
            ? new Rect(Left, Top, Width, Height)
            : RestoreBounds;
        if (bounds.Width < 640 || bounds.Height < 420) return;
        var s = _profile.Settings;
        s.WindowBoundsSaved = true;
        s.WindowLeft = bounds.Left;
        s.WindowTop = bounds.Top;
        s.WindowWidth = bounds.Width;
        s.WindowHeight = bounds.Height;
        s.WindowMaximized = WindowState == WindowState.Maximized;
    }
}

using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Win32;
using VelarBrowser.Blocking;
using VelarBrowser.Services;
using VelarBrowser.Storage;
using AppTheme = VelarBrowser.Models.ThemeMode;

namespace VelarBrowser.Views;

public enum SettingsSection
{
    Appearance,
    Tabs,
    Search,
    Shield,
    Bookmarks,
    Extensions,
    Profiles,
    Data,
    About
}

public partial class SettingsWindow : Window
{
    private readonly ProfileStore _profile;
    private readonly RuleStore _rules;
    private readonly ExtensionService _extensions;
    private readonly Dictionary<BrowserBookmarkSource, TextBlock> _importResults = new();
    private DispatcherTimer? _extensionsRetry;
    private int _extensionsRetryAttempts;

    public SettingsSection InitialSection { get; set; } = SettingsSection.Appearance;

    public Action<string>? OpenUrl { get; set; }

    public Func<ClearDataRequest, Task<bool>>? ClearDataAsync { get; set; }

    public Action? ReloadExtensions { get; set; }

    public Func<CoreWebView2?>? CoreProvider { get; set; }

    public PasswordVaultService? Passwords { get; set; }

    public SettingsWindow(ProfileStore profile, ThemeService theme, RuleStore rules, ExtensionService extensions)
    {
        InitializeComponent();
        _profile = profile;
        _rules = rules;
        _extensions = extensions;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        InitializeValues();
        SelectSection(InitialSection);
        _ = RefreshExtensionsAsync();
    }

    private void InitializeValues()
    {
        var settings = _profile.Settings;
        switch (settings.Theme)
        {
            case AppTheme.Light:
                ThemeLight.IsChecked = true;
                break;
            case AppTheme.Dark:
                ThemeDark.IsChecked = true;
                break;
            default:
                ThemeSystem.IsChecked = true;
                break;
        }

        switch (settings.SiteTheme)
        {
            case AppTheme.Light:
                SiteThemeLight.IsChecked = true;
                break;
            case AppTheme.Dark:
                SiteThemeDark.IsChecked = true;
                break;
            default:
                SiteThemeSystem.IsChecked = true;
                break;
        }

        foreach (var swatch in new[] { AccentGreen, AccentBlue, AccentViolet, AccentOrange, AccentRose, AccentSlate })
        {
            swatch.IsChecked = string.Equals(swatch.Tag as string, settings.AccentColor,
                StringComparison.OrdinalIgnoreCase);
        }
        if (new[] { AccentGreen, AccentBlue, AccentViolet, AccentOrange, AccentRose, AccentSlate }
                .All(s => s.IsChecked != true))
        {
            AccentGreen.IsChecked = true;
        }
        BookmarksBarCombo.SelectedIndex = settings.ShowBookmarksBar ? 0 : 1;
        NewTabBackgroundCombo.SelectedIndex = settings.NewTabBackground switch
        {
            "dark" => 1,
            "light" => 2,
            _ => 0
        };

        switch (settings.SearchEngine)
        {
            case "DuckDuckGo":
                SearchDuck.IsChecked = true;
                break;
            case "Bing":
                SearchBing.IsChecked = true;
                break;
            case "Brave":
                SearchBrave.IsChecked = true;
                break;
            default:
                SearchGoogle.IsChecked = true;
                break;
        }

        switch (settings.HibernateMinutes)
        {
            case <= 0:
                HibernateNever.IsChecked = true;
                break;
            case <= 5:
                Hibernate5.IsChecked = true;
                break;
            case <= 15:
                Hibernate15.IsChecked = true;
                break;
            case <= 30:
                Hibernate30.IsChecked = true;
                break;
            default:
                Hibernate60.IsChecked = true;
                break;
        }

        VerticalTabsBox.IsChecked = settings.VerticalTabs;
        RailCollapsedBox.IsChecked = settings.TabRailCollapsed;
        CompactTabsBox.IsChecked = settings.CompactTabs;
        MiddleClickClosesTabsBox.IsChecked = settings.MiddleClickClosesTabs;
        VerticalTabsRightBox.IsChecked = settings.VerticalTabsRight;
        RailScrollbarsBox.IsChecked = settings.RailScrollbars;
        ShowHomeButtonBox.IsChecked = settings.ShowHomeButton;
        AutofillSuggestionsBox.IsChecked = settings.AutofillSuggestions;
        RailWidthSlider.Value = Math.Clamp(settings.TabRailWidth, 64, 420);
        RailWidthLabel.Text = $"{Math.Round(RailWidthSlider.Value)} px";
        switch (settings.StartupMode)
        {
            case "newtab":
                StartupNewTabOption.IsChecked = true;
                break;
            case "custom":
                StartupCustomOption.IsChecked = true;
                break;
            default:
                StartupSessionOption.IsChecked = true;
                break;
        }
        StartupUrlsBox.Text = string.Join(Environment.NewLine, settings.StartupUrls);
        StartupMode_Changed(this, new RoutedEventArgs());
        SavePasswordsBox.IsChecked = settings.SavePasswords;
        ShieldBox.IsChecked = settings.ShieldEnabled;
        HttpsBox.IsChecked = settings.HttpsOnly;

        BuildImportSources();
        UpdateBookmarkCounts();
        UpdateShieldStats();
        UpdateDataCounts();

        var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 1, 0);
        AboutVersionText.Text = $"Velar Browser {version.Major}.{version.Minor}.{Math.Max(0, version.Build)}";
        AboutFiltersText.Text = _rules.IsLoaded
            ? $"Filtros {FormatVersion(_rules.Version)} · {_rules.HostCount:N0} domínios · {_rules.PatternCount:N0} padrões"
            : "Pacote de filtros indisponível nesta instalação.";
        try
        {
            AboutVersionText.Text += $" · WebView2 {CoreWebView2Environment.GetAvailableBrowserVersionString()}";
        }
        catch (Exception)
        {
            // The runtime string is optional context for the about page.
        }
    }

    private void SelectSection(SettingsSection section)
    {
        NavList.SelectedIndex = (int)section;
        ShowPage(section);
        ContentScroll.ScrollToTop();
    }

    private void ShowPage(SettingsSection section)
    {
        PageAppearance.Visibility = section == SettingsSection.Appearance ? Visibility.Visible : Visibility.Collapsed;
        PageTabs.Visibility = section == SettingsSection.Tabs ? Visibility.Visible : Visibility.Collapsed;
        PageSearch.Visibility = section == SettingsSection.Search ? Visibility.Visible : Visibility.Collapsed;
        PageShield.Visibility = section == SettingsSection.Shield ? Visibility.Visible : Visibility.Collapsed;
        PageBookmarks.Visibility = section == SettingsSection.Bookmarks ? Visibility.Visible : Visibility.Collapsed;
        PageExtensions.Visibility = section == SettingsSection.Extensions ? Visibility.Visible : Visibility.Collapsed;
        PageProfiles.Visibility = section == SettingsSection.Profiles ? Visibility.Visible : Visibility.Collapsed;
        PageData.Visibility = section == SettingsSection.Data ? Visibility.Visible : Visibility.Collapsed;
        PageAbout.Visibility = section == SettingsSection.About ? Visibility.Visible : Visibility.Collapsed;

        switch (section)
        {
            case SettingsSection.Bookmarks:
                UpdateBookmarkCounts();
                break;
            case SettingsSection.Extensions:
                _ = RefreshExtensionsAsync();
                break;
            case SettingsSection.Profiles:
                BuildProfiles();
                break;
            case SettingsSection.Data:
                UpdateDataCounts();
                break;
            case SettingsSection.Shield:
                UpdateShieldStats();
                break;
        }
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedIndex < 0) return;
        ShowPage((SettingsSection)NavList.SelectedIndex);
    }

    private void UpdateBookmarkCounts()
    {
        var count = _profile.Bookmarks.Count;
        BookmarksCountText.Text = count == 0
            ? "Nenhum favorito salvo ainda."
            : $"{count:N0} favorito(s) salvo(s).";
        DataBookmarksCount.Text = $"{count:N0} favorito(s) salvo(s).";
    }

    private void UpdateShieldStats()
    {
        ShieldStatsText.Text = $"Bloqueios acumulados: {_profile.Settings.TotalBlocked:N0}.";
        ShieldFiltersText.Text = _rules.IsLoaded
            ? $"Pacote {FormatVersion(_rules.Version)} com {_rules.HostCount:N0} domínios e {_rules.PatternCount:N0} padrões."
            : "Pacote de filtros ausente: o escudo não bloqueia nada até os filtros serem instalados.";
    }

    private void UpdateDataCounts()
    {
        DataHistoryCount.Text = $"{_profile.History.Count:N0} entrada(s) no histórico.";
        DataBookmarksCount.Text = $"{_profile.Bookmarks.Count:N0} favorito(s) salvo(s).";
        var passwords = Passwords?.Count ?? 0;
        PasswordsCountText.Text = passwords == 0
            ? "Nenhuma senha salva."
            : $"{passwords:N0} senha(s) salva(s).";
    }

    private void BuildImportSources()
    {
        ImportSourcesPanel.Children.Clear();
        _importResults.Clear();
        var sources = BookmarkImporter.DetectSources();
        if (sources.Count == 0)
        {
            ImportSourcesPanel.Children.Add(new TextBlock
            {
                Text = "Chrome, Edge, Brave, Vivaldi ou Opera não foram encontrados. Use a importação por arquivo HTML.",
                Style = (Style)FindResource("RowHint")
            });
            return;
        }

        foreach (var source in sources)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = source.Name, FontSize = 12, FontWeight = FontWeights.SemiBold });
            var result = new TextBlock
            {
                FontSize = 10,
                Foreground = (Brush)FindResource("TextSecondary"),
                TextWrapping = TextWrapping.Wrap
            };
            text.Children.Add(result);
            row.Children.Add(text);

            var button = new Button
            {
                Content = "Importar",
                Tag = source,
                Style = (Style)FindResource("ActionButton"),
                VerticalAlignment = VerticalAlignment.Center
            };
            button.Click += ImportSource_Click;
            Grid.SetColumn(button, 1);
            row.Children.Add(button);

            ImportSourcesPanel.Children.Add(row);
            _importResults[source] = result;
        }
    }

    private void ImportSource_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: BrowserBookmarkSource source }) return;
        var result = BookmarkImporter.Import(_profile, source);
        if (_importResults.TryGetValue(source, out var status)) status.Text = result.Summary;
        ImportStatusText.Text = result.Summary;
        FooterStatus.Text = result.Summary;
        UpdateBookmarkCounts();
        UpdateDataCounts();
    }

    private void ImportHtml_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Escolha o arquivo de favoritos exportado",
            Filter = "Favoritos (*.html;*.htm)|*.html;*.htm|Todos os arquivos|*.*"
        };
        if (dialog.ShowDialog(this) != true) return;
        var result = BookmarkImporter.ImportFile(_profile, dialog.FileName);
        ImportStatusText.Text = result.Summary;
        FooterStatus.Text = result.Summary;
        UpdateBookmarkCounts();
        UpdateDataCounts();
    }

    private static readonly string[] GoogleSessionCookies =
    {
        "SID", "HSID", "SSID", "APISID", "SAPISID",
        "__Secure-1PSID", "__Secure-3PSID", "__Secure-1PSIDTS", "__Secure-3PSIDTS"
    };

    private async Task RefreshGoogleAccountAsync()
    {
        var core = CoreProvider?.Invoke();
        if (core is null)
        {
            GoogleAccountText.Text = "Abra uma aba do navegador para verificar a conta Google deste perfil.";
            return;
        }
        try
        {
            var cookies = await core.CookieManager.GetCookiesAsync("https://accounts.google.com");
            var signedIn = cookies.Any(c => GoogleSessionCookies.Contains(c.Name, StringComparer.Ordinal)
                                            && !string.IsNullOrEmpty(c.Value));
            GoogleAccountText.Text = signedIn
                ? "Conta Google conectada neste perfil. O login fica salvo neste computador."
                : "Nenhuma conta Google conectada. Entre uma vez e o login fica salvo neste perfil.";
            GoogleSignInButton.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
            GoogleManageButton.Visibility = signedIn ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            GoogleAccountText.Text = "Não foi possível verificar a conta Google agora.";
        }
    }

    private void GoogleSignIn_Click(object sender, RoutedEventArgs e) =>
        OpenUrl?.Invoke("https://accounts.google.com/");

    private void GoogleManage_Click(object sender, RoutedEventArgs e) =>
        OpenUrl?.Invoke("https://myaccount.google.com/");

    private void AboutGithub_Click(object sender, RoutedEventArgs e) =>
        OpenUrl?.Invoke("https://github.com/Velar-Labs/Velar-Browser");

    private void AboutReleases_Click(object sender, RoutedEventArgs e) =>
        OpenUrl?.Invoke("https://github.com/Velar-Labs/Velar-Browser/releases");

    private void BuildProfiles()
    {
        _ = RefreshGoogleAccountAsync();
        ProfilesList.Children.Clear();
        var sources = BrowserProfileImporter.DetectSources();
        ProfilesEmptyText.Visibility = sources.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ProfilesStatusText.Text = sources.Length == 0
            ? ""
            : $"{sources.Length} perfil(is) encontrado(s) neste computador.";
        foreach (var source in sources)
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var avatar = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Background = (Brush)FindResource("AccentSoft"),
                Margin = new Thickness(0, 0, 12, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = source.Browser[..1],
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("AccentText"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            row.Children.Add(avatar);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock
            {
                Text = source.DisplayName,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("TextPrimary")
            });
            text.Children.Add(new TextBlock
            {
                Text = "Favoritos e histórico vêm junto; a conta Google é usada no perfil do Velar",
                FontSize = 11,
                Foreground = (Brush)FindResource("TextSecondary"),
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            var button = new Button
            {
                Content = "Importar",
                Tag = source,
                Style = (Style)FindResource("ActionButton"),
                VerticalAlignment = VerticalAlignment.Center
            };
            button.Click += ImportProfile_Click;
            Grid.SetColumn(button, 2);
            row.Children.Add(button);

            ProfilesList.Children.Add(row);
        }
    }

    private async void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: BrowserProfileImporter.ProfileSource source } button) return;
        button.IsEnabled = false;
        button.Content = "Importando…";
        ProfilesStatusText.Text = $"Importando o perfil {source.DisplayName}…";
        try
        {
            var result = await BrowserProfileImporter.RunAsync(_profile, CoreProvider?.Invoke(),
                force: true, chosen: source);
            ProfilesStatusText.Text = result;
            FooterStatus.Text = result;
            UpdateBookmarkCounts();
            UpdateDataCounts();
        }
        catch (Exception ex)
        {
            ProfilesStatusText.Text = "Falha ao importar: " + ex.Message;
        }
        finally
        {
            button.IsEnabled = true;
            button.Content = "Importar";
        }
    }

    private const string EngineStartingMessage = "Abrindo o motor do navegador…";

    private async Task RefreshExtensionsAsync()
    {
        if (!_extensions.IsReady)
        {
            ExtensionsStatusText.Text = EngineStartingMessage;
            StartExtensionsRetry();
            return;
        }
        StopExtensionsRetry();
        try
        {
            var list = await _extensions.ListAsync();
            ExtensionsList.ItemsSource = list;
            ExtensionsEmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (ExtensionsStatusText.Text == EngineStartingMessage) ExtensionsStatusText.Text = "";
        }
        catch (Exception ex)
        {
            ExtensionsStatusText.Text = "Não foi possível listar as extensões: " + ex.Message;
        }
    }

    private void StartExtensionsRetry()
    {
        _extensionsRetry ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _extensionsRetry.Tick -= ExtensionsRetry_Tick;
        _extensionsRetry.Tick += ExtensionsRetry_Tick;
        _extensionsRetryAttempts = 0;
        _extensionsRetry.Start();
    }

    private void StopExtensionsRetry()
    {
        _extensionsRetry?.Stop();
        _extensionsRetry = null;
    }

    private async void ExtensionsRetry_Tick(object? sender, EventArgs e)
    {
        _extensionsRetryAttempts++;
        if (_extensionsRetryAttempts > 20)
        {
            StopExtensionsRetry();
            ExtensionsStatusText.Text = "O motor do navegador não iniciou. Feche as configurações e abra uma página.";
            return;
        }
        await RefreshExtensionsAsync();
    }

    private async void ExtensionRefresh_Click(object sender, RoutedEventArgs e) => await RefreshExtensionsAsync();

    private async void ExtensionToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle || toggle.DataContext is not InstalledExtension extension) return;
        var enable = toggle.IsChecked == true;
        try
        {
            await _extensions.SetEnabledAsync(extension.Id, enable);
            ExtensionsStatusText.Text = enable
                ? $"{extension.Name} ativada."
                : $"{extension.Name} desativada.";
            ReloadExtensions?.Invoke();
            await RefreshExtensionsAsync();
        }
        catch (Exception ex)
        {
            toggle.IsChecked = !enable;
            ExtensionsStatusText.Text = "Falha ao alterar a extensão: " + ex.Message;
        }
    }

    private void ExtensionLearnMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: InstalledExtension extension })
        {
            OpenUrl?.Invoke(extension.StoreUrl);
        }
    }

    private async void ExtensionRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: InstalledExtension extension }) return;
        var answer = MessageBox.Show(this, $"Remover a extensão \"{extension.Name}\"?",
            "Velar Browser", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (answer != MessageBoxResult.Yes) return;
        try
        {
            await _extensions.RemoveAsync(extension.Id);
            ExtensionsStatusText.Text = $"{extension.Name} removida.";
            ReloadExtensions?.Invoke();
            await RefreshExtensionsAsync();
        }
        catch (Exception ex)
        {
            ExtensionsStatusText.Text = "Falha ao remover: " + ex.Message;
        }
    }

    private async void InstallStore_Click(object sender, RoutedEventArgs e)
    {
        if (ExtensionService.ParseExtensionId(StoreUrlBox.Text) is null)
        {
            ExtensionsStatusText.Text = "Cole o link da Chrome Web Store ou o ID de 32 letras da extensão.";
            return;
        }
        InstallStoreButton.IsEnabled = false;
        ExtensionsStatusText.Text = "Baixando o pacote oficial da Chrome Web Store…";
        try
        {
            var name = await _extensions.InstallFromWebStoreAsync(StoreUrlBox.Text);
            ExtensionsStatusText.Text = $"{name} instalada. As páginas abertas serão recarregadas.";
            StoreUrlBox.Text = "";
            ReloadExtensions?.Invoke();
            await RefreshExtensionsAsync();
        }
        catch (Exception ex)
        {
            ExtensionsStatusText.Text = "Não foi possível instalar: " + ex.Message;
        }
        finally
        {
            InstallStoreButton.IsEnabled = true;
        }
    }

    private async void InstallFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Pasta da extensão (contém manifest.json)" };
        if (dialog.ShowDialog(this) != true) return;
        var confirm = MessageBox.Show(this,
            "Extensões executam código dentro do navegador e podem ler e alterar os sites que você abre.\n\n" +
            "Instale apenas pastas de origem confiável — de preferência um pacote baixado da loja oficial.",
            "Instalar extensão de uma pasta",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (confirm != MessageBoxResult.Yes) return;
        try
        {
            var name = await _extensions.InstallFromFolderAsync(dialog.FolderName);
            ExtensionsStatusText.Text = $"{name} instalada.";
            ReloadExtensions?.Invoke();
            await RefreshExtensionsAsync();
        }
        catch (Exception ex)
        {
            ExtensionsStatusText.Text = "Não foi possível instalar: " + ex.Message;
        }
    }

    private async void ClearData_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ClearDataWindow(_profile) { Owner = this };
        if (dialog.ShowDialog() != true || dialog.Request is not { } request) return;
        ClearDataButton.IsEnabled = false;
        DataStatusText.Text = "Excluindo…";
        try
        {
            var ok = ClearDataAsync is null
                ? ClearLocally(request)
                : await ClearDataAsync(request);
            DataStatusText.Text = ok
                ? "Dados de navegação excluídos."
                : "Não foi possível excluir os dados.";
        }
        catch (Exception ex)
        {
            DataStatusText.Text = "Falha ao excluir: " + ex.Message;
        }
        finally
        {
            ClearDataButton.IsEnabled = true;
            UpdateDataCounts();
        }
    }

    private bool ClearLocally(ClearDataRequest request)
    {
        if (request.Kinds.HasFlag(ClearDataKinds.History)) _profile.ClearHistory(request.Start);
        return true;
    }

    private void ViewPasswords_Click(object sender, RoutedEventArgs e)
    {
        if (Passwords is null)
        {
            DataStatusText.Text = "O cofre de senhas ainda não iniciou.";
            return;
        }
        var window = new PasswordsWindow(Passwords) { Owner = this };
        window.ShowDialog();
        UpdateDataCounts();
    }

    private void ManageExtensions_Click(object sender, RoutedEventArgs e) => ContentScroll.ScrollToTop();

    private void ExtensionShortcuts_Click(object sender, RoutedEventArgs e)
    {
        MessageBox.Show(this,
            "Atalhos do Velar:\n\n" +
            "Ctrl+T  nova aba\nCtrl+W  fechar aba\nCtrl+Shift+T  reabrir aba\n" +
            "Ctrl+L  barra de endereço\nCtrl+F  localizar na página\nCtrl+R  recarregar\n" +
            "Ctrl+Shift+E  abas laterais\nCtrl+,  configurações\nF11  tela cheia\n\n" +
            "Extensões do WebView2 não registram atalhos próprios como no Chrome.",
            "Atalhos do teclado", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void MoreExtensions_Click(object sender, RoutedEventArgs e) =>
        OpenUrl?.Invoke("https://chromewebstore.google.com/category/extensions");

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        if (_profile.History.Count == 0)
        {
            DataStatusText.Text = "O histórico já está vazio.";
            return;
        }
        if (MessageBox.Show(this, "Apagar todo o histórico?", "Velar Browser",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _profile.ClearHistory();
        UpdateDataCounts();
        DataStatusText.Text = "Histórico apagado.";
    }

    private void ClearBookmarks_Click(object sender, RoutedEventArgs e)
    {
        if (_profile.Bookmarks.Count == 0)
        {
            DataStatusText.Text = "Os favoritos já estão vazios.";
            return;
        }
        if (MessageBox.Show(this, "Apagar todos os favoritos?", "Velar Browser",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        _profile.ClearBookmarks();
        UpdateDataCounts();
        UpdateBookmarkCounts();
        DataStatusText.Text = "Favoritos apagados.";
    }

    private async void ClearCookies_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Limpar cookies, cache e armazenamento dos sites? Você será desconectado deles.",
                "Velar Browser", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        ClearCookiesButton.IsEnabled = false;
        DataStatusText.Text = "Limpando…";
        try
        {
            await _extensions.ClearCookiesAndCacheAsync();
            DataStatusText.Text = "Cookies e cache limpos. Recarregue as abas abertas.";
        }
        catch (Exception ex)
        {
            DataStatusText.Text = "Falha ao limpar: " + ex.Message;
        }
        finally
        {
            ClearCookiesButton.IsEnabled = true;
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var settings = _profile.Settings;
        settings.Theme = ThemeDark.IsChecked == true
            ? AppTheme.Dark
            : ThemeLight.IsChecked == true
                ? AppTheme.Light
                : AppTheme.System;
        settings.SiteTheme = SiteThemeDark.IsChecked == true
            ? AppTheme.Dark
            : SiteThemeLight.IsChecked == true
                ? AppTheme.Light
                : AppTheme.System;
        settings.SearchEngine = SearchDuck.IsChecked == true
            ? "DuckDuckGo"
            : SearchBing.IsChecked == true
                ? "Bing"
                : SearchBrave.IsChecked == true
                    ? "Brave"
                    : "Google";
        settings.HibernateMinutes = HibernateNever.IsChecked == true ? 0
            : Hibernate5.IsChecked == true ? 5
            : Hibernate30.IsChecked == true ? 30
            : Hibernate60.IsChecked == true ? 60
            : 15;
        settings.ShieldEnabled = ShieldBox.IsChecked == true;
        settings.HttpsOnly = HttpsBox.IsChecked == true;
        settings.VerticalTabs = VerticalTabsBox.IsChecked == true;
        settings.TabRailCollapsed = settings.VerticalTabs && RailCollapsedBox.IsChecked == true;
        settings.CompactTabs = CompactTabsBox.IsChecked == true;
        settings.MiddleClickClosesTabs = MiddleClickClosesTabsBox.IsChecked == true;
        settings.VerticalTabsRight = VerticalTabsRightBox.IsChecked == true;
        settings.RailScrollbars = RailScrollbarsBox.IsChecked == true;
        settings.ShowHomeButton = ShowHomeButtonBox.IsChecked == true;
        settings.AutofillSuggestions = AutofillSuggestionsBox.IsChecked == true;
        settings.TabRailWidth = Math.Round(RailWidthSlider.Value);
        settings.ShowBookmarksBar = BookmarksBarCombo.SelectedIndex != 1;
        settings.NewTabBackground = NewTabBackgroundCombo.SelectedIndex switch
        {
            1 => "dark",
            2 => "light",
            _ => "photo"
        };
        settings.AccentColor = new[]
            {
                AccentGreen, AccentBlue, AccentViolet, AccentOrange, AccentRose, AccentSlate
            }
            .FirstOrDefault(swatch => swatch.IsChecked == true)?.Tag as string ?? "green";
        settings.StartupMode = StartupCustomOption.IsChecked == true ? "custom"
            : StartupNewTabOption.IsChecked == true ? "newtab"
            : "session";
        settings.StartupUrls = StartupUrlsBox.Text
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
        settings.SavePasswords = SavePasswordsBox.IsChecked == true;
        _profile.Save();
        DialogResult = true;
    }

    private void StartupMode_Changed(object sender, RoutedEventArgs e)
    {
        if (StartupUrlsPanel is null) return;
        StartupUrlsPanel.Visibility = StartupCustomOption.IsChecked == true
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RailWidthSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (RailWidthLabel != null)
        {
            RailWidthLabel.Text = $"{Math.Round(e.NewValue)} px";
        }
    }

    private void CancelButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void CloseButton_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Header_MouseLeftButtonDown(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (e.ButtonState == System.Windows.Input.MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private static string FormatVersion(string version) =>
        DateTimeOffset.TryParse(version, out var parsed)
            ? parsed.LocalDateTime.ToString("dd/MM/yyyy")
            : version;
}

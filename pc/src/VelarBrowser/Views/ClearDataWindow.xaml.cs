using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using VelarBrowser.Services;
using VelarBrowser.Storage;

namespace VelarBrowser.Views;

public partial class ClearDataWindow : Window
{
    private readonly ProfileStore? _profile;
    private bool _syncing;

    public ClearDataRequest? Request { get; private set; }

    public ClearDataWindow(ProfileStore? profile = null)
    {
        InitializeComponent();
        _profile = profile;
        HistoryHint.Text = profile is null || profile.History.Count == 0
            ? "Páginas visitadas neste computador."
            : $"{profile.History.Count:N0} página(s) visitada(s).";
        if (profile is not null) LoadOnExitSettings(profile.Settings);
    }

    private void LoadOnExitSettings(Models.AppSettings settings)
    {
        _syncing = true;
        ClearOnExitBox.IsChecked = settings.ClearOnExit;
        OnExitHistoryCheck.IsChecked = settings.ClearOnExitKinds.HasFlag(ClearDataKinds.History);
        OnExitCookiesCheck.IsChecked = settings.ClearOnExitKinds.HasFlag(ClearDataKinds.Cookies);
        OnExitCacheCheck.IsChecked = settings.ClearOnExitKinds.HasFlag(ClearDataKinds.Cache);
        OnExitDownloadsCheck.IsChecked = settings.ClearOnExitKinds.HasFlag(ClearDataKinds.Downloads);
        OnExitPasswordsCheck.IsChecked = settings.ClearOnExitKinds.HasFlag(ClearDataKinds.Passwords);
        OnExitPermissionsCheck.IsChecked = settings.ClearOnExitKinds.HasFlag(ClearDataKinds.SiteSettings);
        var range = settings.ClearOnExitRange;
        OnExit15.IsChecked = range == ClearDataRange.Last15Minutes;
        OnExitHour.IsChecked = range == ClearDataRange.LastHour;
        OnExit24.IsChecked = range == ClearDataRange.LastDay;
        OnExitMoreCombo.SelectedIndex = range switch
        {
            ClearDataRange.LastWeek => 1,
            ClearDataRange.LastFourWeeks => 2,
            ClearDataRange.AllTime => 3,
            _ => 0
        };
        _syncing = false;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (PageClear is null || PageOnExit is null) return;
        var onExit = TabOnExit.IsChecked == true;
        PageClear.Visibility = onExit ? Visibility.Collapsed : Visibility.Visible;
        PageOnExit.Visibility = onExit ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.Visibility = onExit ? Visibility.Collapsed : Visibility.Visible;
        SaveOnExitButton.Visibility = onExit ? Visibility.Visible : Visibility.Collapsed;
    }

    private void RangeChip_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncing || MoreCombo is null) return;
        _syncing = true;
        MoreCombo.SelectedIndex = 0;
        _syncing = false;
    }

    private void MoreCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || MoreCombo is null) return;
        if (MoreCombo.SelectedIndex <= 0) return;
        _syncing = true;
        Range15.IsChecked = false;
        RangeHour.IsChecked = false;
        Range24.IsChecked = false;
        _syncing = false;
    }

    private void OnExitRangeChip_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncing || OnExitMoreCombo is null) return;
        _syncing = true;
        OnExitMoreCombo.SelectedIndex = 0;
        _syncing = false;
    }

    private void OnExitMoreCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncing || OnExitMoreCombo is null) return;
        if (OnExitMoreCombo.SelectedIndex <= 0) return;
        _syncing = true;
        OnExit15.IsChecked = false;
        OnExitHour.IsChecked = false;
        OnExit24.IsChecked = false;
        _syncing = false;
    }

    private ClearDataRange SelectedRange()
    {
        if (Range15.IsChecked == true) return ClearDataRange.Last15Minutes;
        if (RangeHour.IsChecked == true) return ClearDataRange.LastHour;
        return MoreCombo.SelectedIndex switch
        {
            1 => ClearDataRange.LastWeek,
            2 => ClearDataRange.LastFourWeeks,
            3 => ClearDataRange.AllTime,
            _ => Range24.IsChecked == true ? ClearDataRange.LastDay : ClearDataRange.LastHour
        };
    }

    private ClearDataRange SelectedOnExitRange()
    {
        if (OnExit15.IsChecked == true) return ClearDataRange.Last15Minutes;
        if (OnExitHour.IsChecked == true) return ClearDataRange.LastHour;
        return OnExitMoreCombo.SelectedIndex switch
        {
            1 => ClearDataRange.LastWeek,
            2 => ClearDataRange.LastFourWeeks,
            3 => ClearDataRange.AllTime,
            _ => OnExit24.IsChecked == true ? ClearDataRange.LastDay : ClearDataRange.LastHour
        };
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        var kinds = ClearDataKinds.None;
        if (HistoryCheck.IsChecked == true) kinds |= ClearDataKinds.History;
        if (DownloadsCheck.IsChecked == true) kinds |= ClearDataKinds.Downloads;
        if (CookiesCheck.IsChecked == true) kinds |= ClearDataKinds.Cookies;
        if (CacheCheck.IsChecked == true) kinds |= ClearDataKinds.Cache;
        if (PasswordsCheck.IsChecked == true) kinds |= ClearDataKinds.Passwords;
        if (PermissionsCheck.IsChecked == true) kinds |= ClearDataKinds.SiteSettings;
        if (kinds == ClearDataKinds.None)
        {
            StatusText.Text = "Escolha pelo menos um item para excluir.";
            return;
        }
        var (start, end) = ClearDataRanges.Resolve(SelectedRange(), DateTime.Now);
        Request = new ClearDataRequest { Kinds = kinds, Start = start, End = end };
        DialogResult = true;
    }

    private void SaveOnExit_Click(object sender, RoutedEventArgs e)
    {
        if (_profile is null) return;
        var kinds = ClearDataKinds.None;
        if (OnExitHistoryCheck.IsChecked == true) kinds |= ClearDataKinds.History;
        if (OnExitCookiesCheck.IsChecked == true) kinds |= ClearDataKinds.Cookies;
        if (OnExitCacheCheck.IsChecked == true) kinds |= ClearDataKinds.Cache;
        if (OnExitDownloadsCheck.IsChecked == true) kinds |= ClearDataKinds.Downloads;
        if (OnExitPasswordsCheck.IsChecked == true) kinds |= ClearDataKinds.Passwords;
        if (OnExitPermissionsCheck.IsChecked == true) kinds |= ClearDataKinds.SiteSettings;
        if (ClearOnExitBox.IsChecked == true && kinds == ClearDataKinds.None)
        {
            OnExitStatusText.Text = "Escolha pelo menos um item para limpar ao sair.";
            OnExitStatusText.Foreground = (System.Windows.Media.Brush)FindResource("Danger");
            return;
        }
        _profile.Settings.ClearOnExit = ClearOnExitBox.IsChecked == true;
        _profile.Settings.ClearOnExitKinds = kinds;
        _profile.Settings.ClearOnExitRange = SelectedOnExitRange();
        _profile.Save();
        OnExitStatusText.Text = _profile.Settings.ClearOnExit
            ? "Pronto: os itens marcados serão apagados quando o Velar fechar."
            : "A limpeza automática ao sair está desativada.";
        OnExitStatusText.Foreground = (System.Windows.Media.Brush)FindResource("TextSecondary");
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }
}

using System.Windows;
using System.Windows.Input;
using VelarBrowser.Services;

namespace VelarBrowser.Views;

public partial class ClearDataWindow : Window
{
    private static readonly ClearDataRange[] Ranges =
    {
        ClearDataRange.LastHour,
        ClearDataRange.LastDay,
        ClearDataRange.LastWeek,
        ClearDataRange.LastFourWeeks,
        ClearDataRange.AllTime
    };

    public ClearDataRequest? Request { get; private set; }

    public ClearDataWindow()
    {
        InitializeComponent();
        RangeCombo.SelectedIndex = 3;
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

        var index = Math.Clamp(RangeCombo.SelectedIndex, 0, Ranges.Length - 1);
        var (start, end) = ClearDataRanges.Resolve(Ranges[index], DateTime.Now);
        Request = new ClearDataRequest { Kinds = kinds, Start = start, End = end };
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }
}

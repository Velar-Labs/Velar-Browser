using System.Windows;
using VelarBrowser.Storage;
using ThemeMode = VelarBrowser.Models.ThemeMode;

namespace VelarBrowser.Views;

public partial class SettingsWindow : Window
{
    private readonly ProfileStore _profile;

    public SettingsWindow(ProfileStore profile)
    {
        InitializeComponent();
        _profile = profile;
        var settings = profile.Settings;
        ThemeBox.SelectedIndex = (int)settings.Theme;
        SearchBox.SelectedIndex = settings.SearchEngine switch
        {
            "DuckDuckGo" => 1,
            "Bing" => 2,
            _ => 0
        };
        HibernateBox.SelectedIndex = settings.HibernateMinutes switch
        {
            <= 5 => 0,
            <= 15 => 1,
            <= 30 => 2,
            _ => 3
        };
        ShieldBox.IsChecked = settings.ShieldEnabled;
        HttpsBox.IsChecked = settings.HttpsOnly;

        SaveButton.Click += (_, _) => Save();
        CancelButton.Click += (_, _) => DialogResult = false;
    }

    private void Save()
    {
        var settings = _profile.Settings;
        settings.Theme = (ThemeMode)Math.Max(0, ThemeBox.SelectedIndex);
        settings.SearchEngine = SearchBox.SelectedIndex switch
        {
            1 => "DuckDuckGo",
            2 => "Bing",
            _ => "Google"
        };
        settings.HibernateMinutes = HibernateBox.SelectedIndex switch
        {
            0 => 5,
            2 => 30,
            3 => 60,
            _ => 15
        };
        settings.ShieldEnabled = ShieldBox.IsChecked == true;
        settings.HttpsOnly = HttpsBox.IsChecked == true;
        _profile.Save();
        DialogResult = true;
    }
}

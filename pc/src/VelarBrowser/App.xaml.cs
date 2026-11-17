using System.IO;
using System.Windows;
using VelarBrowser.Blocking;
using VelarBrowser.Core;
using VelarBrowser.Services;
using VelarBrowser.Storage;
using VelarBrowser.Views;

namespace VelarBrowser;

public partial class App : Application
{
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.Ensure();

        if (e.Args.Length > 0 && e.Args[0] == "--smoke")
        {
            var url = e.Args.Length > 1 ? e.Args[1] : "https://example.com";
            var output = e.Args.Length > 2 ? e.Args[2] : Path.Combine(AppContext.BaseDirectory, "smoke");
            string? pack = null;
            for (var i = 3; i < e.Args.Length - 1; i++)
            {
                if (e.Args[i] == "--pack") pack = e.Args[i + 1];
            }
            try
            {
                var ok = await SmokeRunner.RunAsync(url, output, pack);
                Shutdown(ok ? 0 : 1);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(output);
                await File.WriteAllTextAsync(Path.Combine(output, "smoke-error.txt"), ex.ToString());
                Shutdown(1);
            }
            return;
        }

        var rules = RuleStore.Load(AppPaths.Filters);
        var profile = ProfileStore.Create();
        var theme = new ThemeService(this);
        theme.Apply(profile.Settings.Theme, profile.Settings.AccentColor);
        var window = new MainWindow(profile, rules, theme, ParseSettingsSection(e.Args));
        MainWindow = window;
        window.Show();
    }

    private static SettingsSection? ParseSettingsSection(string[] args)
    {
        var index = Array.FindIndex(args, a => a == "--settings");
        if (index < 0 || index + 1 >= args.Length) return null;
        return args[index + 1].ToLowerInvariant() switch
        {
            "appearance" => SettingsSection.Appearance,
            "tabs" => SettingsSection.Tabs,
            "search" => SettingsSection.Search,
            "shield" => SettingsSection.Shield,
            "bookmarks" => SettingsSection.Bookmarks,
            "extensions" => SettingsSection.Extensions,
            "data" => SettingsSection.Data,
            "about" => SettingsSection.About,
            _ => null
        };
    }
}

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using VelarBrowser.Blocking;
using VelarBrowser.Core;
using VelarBrowser.Services;
using VelarBrowser.Storage;
using VelarBrowser.Views;

namespace VelarBrowser;

public partial class App : Application
{
    private Mutex? _instanceMutex;

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.Ensure();
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            CrashLog.Write("AppDomain", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            CrashLog.Write("Task", args.Exception);
            args.SetObserved();
        };
        DispatcherUnhandledException += (_, args) =>
        {
            CrashLog.Write("Dispatcher", args.Exception);
            args.Handled = true;
        };

        // WebView2 cannot share a user data folder between two running instances: the second one
        // ends up with a broken profile (dead renderer, half loaded sites). Keep a single instance.
        _instanceMutex = new Mutex(true, "VelarBrowser.SingleInstance", out var createdNew);
        if (!createdNew)
        {
            ActivateExistingWindow();
            Shutdown(0);
            return;
        }

        var resetIndex = Array.FindIndex(e.Args, a => a == "--reset-site");
        if (resetIndex >= 0 && resetIndex + 1 < e.Args.Length)
        {
            var target = e.Args[resetIndex + 1];
            var ok = await SiteDataReset.RunAsync(target);
            CrashLog.Note($"Reset de site {target}: {(ok ? "ok" : "falhou")}");
            Shutdown(ok ? 0 : 1);
            return;
        }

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

    private static void ActivateExistingWindow()
    {
        foreach (var process in Process.GetProcessesByName("VelarBrowser"))
        {
            var handle = process.MainWindowHandle;
            if (handle == IntPtr.Zero) continue;
            ShowWindow(handle, 9);
            SetForegroundWindow(handle);
            return;
        }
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
            "profiles" => SettingsSection.Profiles,
            "data" => SettingsSection.Data,
            "about" => SettingsSection.About,
            _ => null
        };
    }
}

public static class CrashLog
{
    public static string Path => System.IO.Path.Combine(AppPaths.Root, "crash.log");

    public static void Write(string source, Exception? exception)
    {
        try
        {
            var text = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {source}: {exception}\n\n";
            System.IO.File.AppendAllText(Path, text);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // Logging must never take the browser down.
        }
    }

    public static void Note(string message)
    {
        try
        {
            System.IO.File.AppendAllText(Path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}\n");
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            // Logging must never take the browser down.
        }
    }
}

using System.IO;

namespace VelarBrowser.Storage;

public static class AppPaths
{
    // VELAR_DATA_DIR keeps settings, history and the WebView2 profile in a custom folder,
    // which also lets a portable copy run beside the installed one.
    public static string Root { get; } = ResolveRoot();

    private static string ResolveRoot()
    {
        var custom = Environment.GetEnvironmentVariable("VELAR_DATA_DIR");
        return string.IsNullOrWhiteSpace(custom)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "VelarBrowser")
            : Path.GetFullPath(custom);
    }

    public static string WebView2 => Path.Combine(Root, "WebView2");
    public static string Filters => Path.Combine(AppContext.BaseDirectory, "Filters");
    public static string Assets => Path.Combine(AppContext.BaseDirectory, "Assets");
    public static string Downloads => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public static void Ensure()
    {
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(WebView2);
    }
}

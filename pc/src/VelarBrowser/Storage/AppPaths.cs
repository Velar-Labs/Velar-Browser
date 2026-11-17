using System.IO;

namespace VelarBrowser.Storage;

public static class AppPaths
{
    public static string Root { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VelarBrowser");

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

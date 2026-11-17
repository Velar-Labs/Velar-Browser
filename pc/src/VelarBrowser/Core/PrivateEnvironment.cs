using System.IO;
using Microsoft.Web.WebView2.Core;
using VelarBrowser.Services;

namespace VelarBrowser.Core;

public sealed class PrivateEnvironment : IDisposable
{
    private PrivateEnvironment(string folder, CoreWebView2Environment environment)
    {
        Folder = folder;
        Environment = environment;
    }

    public string Folder { get; }
    public CoreWebView2Environment Environment { get; }

    public static async Task<PrivateEnvironment> CreateAsync()
    {
        var folder = Path.Combine(Path.GetTempPath(), "VelarPrivate", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var env = await CoreWebView2Environment.CreateAsync(
            null, folder, ExtensionService.CreateOptions());
        return new PrivateEnvironment(folder, env);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        }
        catch
        {
            // A locked profile is cleaned up by the OS later.
        }
    }
}

public sealed record SmokeOptions(string Url, string OutputDirectory);
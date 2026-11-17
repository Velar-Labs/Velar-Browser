using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VelarBrowser.Services;
using VelarBrowser.Storage;

namespace VelarBrowser.Core;

/// <summary>Clears every storage kind of one origin (cookies, IndexedDB, caches, workers).</summary>
public static class SiteDataReset
{
    public static async Task<bool> RunAsync(string input)
    {
        if (!Uri.TryCreate(input, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }
        var origin = uri.Scheme + "://" + uri.Authority;
        var window = new Window
        {
            Title = "Velar Browser — reset de site",
            Width = 1,
            Height = 1,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Left = -2000,
            Top = -2000
        };
        var host = new Grid();
        var web = new WebView2();
        host.Children.Add(web);
        window.Content = host;
        try
        {
            window.Show();
            var environment = await CoreWebView2Environment.CreateAsync(
                null, AppPaths.WebView2, ExtensionService.CreateOptions());
            await web.EnsureCoreWebView2Async(environment);
            await web.CoreWebView2.CallDevToolsProtocolMethodAsync(
                "Storage.clearDataForOrigin",
                $"{{\"origin\":\"{origin}\",\"storageTypes\":\"all\"}}");
            return true;
        }
        finally
        {
            host.Children.Remove(web);
            web.Dispose();
            window.Close();
        }
    }
}

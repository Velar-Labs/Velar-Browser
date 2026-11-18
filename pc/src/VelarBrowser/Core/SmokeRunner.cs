using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using VelarBrowser.Blocking;
using VelarBrowser.Services;
using VelarBrowser.Storage;

namespace VelarBrowser.Core;

public sealed class SmokeReport
{
    public string Url { get; set; } = "";
    public string FinalUrl { get; set; } = "";
    public string Title { get; set; } = "";
    public bool NavigationSuccess { get; set; }
    public bool FilterPackLoaded { get; set; }
    public string? FilterPackError { get; set; }
    public string FilterVersion { get; set; } = "";
    public int HostRules { get; set; }
    public int PatternRules { get; set; }
    public int BlockedThisTab { get; set; }
    public long BlockedTotal { get; set; }
    public long ElapsedMs { get; set; }
    public long RamMb { get; set; }
    public string Screenshot { get; set; } = "";
    public string PackDirectory { get; set; } = "";
    public int TranslatedTexts { get; set; }
    public int TranslateFailedBatches { get; set; }
    public string? TranslateScreenshot { get; set; }
    public DateTimeOffset CapturedAt { get; set; } = DateTimeOffset.Now;
}

public static class SmokeRunner
{
    public static async Task<bool> RunAsync(string url, string outputDirectory, string? packDirectory,
        string? translateTarget = null)
    {
        Directory.CreateDirectory(outputDirectory);
        var stopwatch = Stopwatch.StartNew();
        var packDir = packDirectory ?? AppPaths.Filters;
        var rules = RuleStore.Load(packDir);
        var root = Path.Combine(Path.GetTempPath(), "VelarSmoke", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var profile = ProfileStore.Create(root);

        var window = new Window
        {
            Title = "Velar Browser — smoke",
            Width = 1200,
            Height = 800,
            WindowStyle = WindowStyle.None,
            ShowInTaskbar = false,
            Left = 20,
            Top = 20,
            Background = System.Windows.Media.Brushes.Black
        };
        var host = new Grid();
        var web = new WebView2();
        host.Children.Add(web);
        window.Content = host;
        var navOk = false;
        var blocked = 0;
        var title = "";
        var finalUrl = "";

        try
        {
            window.Show();
            var environment = await CoreWebView2Environment.CreateAsync(
                null, Path.Combine(root, "WebView2"));
            await web.EnsureCoreWebView2Async(environment);
            var core = web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.SetVirtualHostNameToFolderMapping(
                "velar.local", AppPaths.Assets, CoreWebView2HostResourceAccessKind.Allow);

            var tab = new BrowserTab { Url = url };
            new ShieldService(rules, profile, _ => { }).Attach(tab, core);
            new CosmeticInjector(rules).Attach(tab, core);

            var navigation = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted += (_, args) => navigation.TrySetResult(args);
            core.Navigate(url);
            var finished = await Task.WhenAny(navigation.Task, Task.Delay(TimeSpan.FromSeconds(45)));
            navOk = finished == navigation.Task && navigation.Task.Result.IsSuccess;
            await Task.Delay(1500);

            blocked = tab.BlockedCount;
            title = core.DocumentTitle;
            finalUrl = core.Source;

            var screenshot = Path.Combine(outputDirectory, "smoke.png");
            await using (var stream = File.Create(screenshot))
            {
                await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            }

            var translatedTexts = 0;
            var failedBatches = 0;
            string? translateScreenshot = null;
            if (translateTarget is { Length: > 0 } target && TranslateService.Supports(finalUrl))
            {
                await core.ExecuteScriptAsync(PageTranslationScript.Build("smoke-" + Guid.NewGuid().ToString("N")));
                var raw = await core.ExecuteScriptAsync(PageTranslationScript.Begin());
                var texts = ReadCollectedTexts(raw);
                if (texts.Length > 0)
                {
                    using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                    var result = await TranslateService.TranslateAsync(texts, target, cancel.Token);
                    translatedTexts = result.Texts.Count(t => !string.IsNullOrEmpty(t));
                    failedBatches = result.FailedBatches;
                    await core.ExecuteScriptAsync(PageTranslationScript.Apply(0, result.Texts));
                    await Task.Delay(1200);
                    translateScreenshot = Path.Combine(outputDirectory, "smoke-translated.png");
                    await using var translatedStream = File.Create(translateScreenshot);
                    await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, translatedStream);
                }
            }

            var report = new SmokeReport
            {
                Url = url,
                FinalUrl = finalUrl,
                Title = title,
                NavigationSuccess = navOk,
                FilterPackLoaded = rules.IsLoaded,
                FilterPackError = rules.LoadError,
                FilterVersion = rules.Version,
                HostRules = rules.HostCount,
                PatternRules = rules.PatternCount,
                BlockedThisTab = blocked,
                BlockedTotal = profile.Settings.TotalBlocked,
                ElapsedMs = stopwatch.ElapsedMilliseconds,
                RamMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024),
                Screenshot = screenshot,
                PackDirectory = packDir,
                TranslatedTexts = translatedTexts,
                TranslateFailedBatches = failedBatches,
                TranslateScreenshot = translateScreenshot
            };
            await File.WriteAllTextAsync(
                Path.Combine(outputDirectory, "smoke.json"),
                JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));

            profile.Save();
            return navOk && rules.IsLoaded;
        }
        finally
        {
            host.Children.Remove(web);
            web.Dispose();
            window.Close();
        }
    }

    private static string[] ReadCollectedTexts(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw == "null") return Array.Empty<string>();
        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (!doc.RootElement.TryGetProperty("texts", out var texts)
                || texts.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            return texts.EnumerateArray()
                .Where(t => t.ValueKind == JsonValueKind.String)
                .Select(t => t.GetString() ?? "")
                .ToArray();
        }
        catch (JsonException)
        {
            return Array.Empty<string>();
        }
    }
}

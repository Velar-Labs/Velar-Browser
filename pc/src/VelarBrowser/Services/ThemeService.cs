using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using ThemeMode = VelarBrowser.Models.ThemeMode;

namespace VelarBrowser.Services;

public sealed class ThemeService : IDisposable
{
    public static readonly IReadOnlyList<(string Key, string Name, string Hex)> Accents = new[]
    {
        ("green", "Verde", "#2DD4A7"),
        ("blue", "Azul", "#4C9AFF"),
        ("violet", "Violeta", "#A78BFA"),
        ("orange", "Laranja", "#FFAA5C"),
        ("rose", "Rosa", "#FF7FA5"),
        ("slate", "Grafite", "#9FB0BC")
    };

    private static readonly Dictionary<string, (string Dark, string DarkSoft, string DarkText,
        string Light, string LightSoft, string LightText)> Palette = new()
    {
        ["green"] = ("#2DD4A7", "#1D3B33", "#9DF0D9", "#0E9F7C", "#D8F3EA", "#075E49"),
        ["blue"] = ("#4C9AFF", "#1B2C44", "#A9CCFF", "#1F6FEB", "#DCE9FD", "#0A3D8F"),
        ["violet"] = ("#A78BFA", "#2A2340", "#D6C8FF", "#7C5CD6", "#E9E1FB", "#4A2E9C"),
        ["orange"] = ("#FFAA5C", "#3A2A1B", "#FFD3A8", "#D97706", "#FCEBD3", "#8A4A00"),
        ["rose"] = ("#FF7FA5", "#3A2028", "#FFC2D4", "#D64576", "#FBDDE8", "#961E48"),
        ["slate"] = ("#9FB0BC", "#232C33", "#D5E0E8", "#4B5A66", "#E3E9ED", "#2B353D")
    };

    private readonly Application _app;
    private bool _watching;
    private bool _disposed;

    public ThemeService(Application app) => _app = app;

    public ThemeMode Current { get; private set; } = ThemeMode.System;
    public ThemeMode EffectiveMode { get; private set; } = ThemeMode.System;
    public string AccentKey { get; private set; } = "green";
    public bool IsDark => EffectiveMode == ThemeMode.Dark;
    public event EventHandler? Changed;

    public static string HexFor(string accent) =>
        Accents.FirstOrDefault(a => a.Key == accent).Hex ?? Accents[0].Hex;

    public void Apply(ThemeMode mode, string accent = "green")
    {
        Current = mode;
        AccentKey = Palette.ContainsKey(accent) ? accent : "green";
        EffectiveMode = Effective(mode);
        Swap(EffectiveMode == ThemeMode.Dark ? "Themes/Dark.xaml" : "Themes/Light.xaml");
        ApplyAccent();
        if (!_watching)
        {
            SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
            _watching = true;
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSystemPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Current != ThemeMode.System || _disposed) return;
        _app.Dispatcher.InvokeAsync(() => Apply(ThemeMode.System, AccentKey));
    }

    private void Swap(string source)
    {
        var dictionary = new ResourceDictionary { Source = new Uri(source, UriKind.Relative) };
        var merged = _app.Resources.MergedDictionaries;
        if (merged.Count > 0) merged[0] = dictionary;
        else merged.Add(dictionary);
    }

    private void ApplyAccent()
    {
        var palette = Palette[AccentKey];
        var dark = EffectiveMode == ThemeMode.Dark;
        var merged = _app.Resources.MergedDictionaries;
        if (merged.Count == 0) return;
        var dictionary = merged[0];
        Set(dictionary, "Accent", dark ? palette.Dark : palette.Light);
        Set(dictionary, "AccentSoft", dark ? palette.DarkSoft : palette.LightSoft);
        Set(dictionary, "AccentText", dark ? palette.DarkText : palette.LightText);
        Set(dictionary, "ShieldOn", dark ? palette.Dark : palette.Light);
    }

    private static void Set(ResourceDictionary dictionary, string key, string hex)
    {
        try
        {
            dictionary[key] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }
        catch (FormatException)
        {
            // Keep the theme's stock brush when the value cannot be parsed.
        }
    }

    private static ThemeMode Effective(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => ThemeMode.Light,
        ThemeMode.Dark => ThemeMode.Dark,
        _ => ReadSystemTheme()
    };

    private static ThemeMode ReadSystemTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            var value = key?.GetValue("AppsUseLightTheme");
            return value is int light && light == 0 ? ThemeMode.Dark : ThemeMode.Light;
        }
        catch
        {
            return ThemeMode.Light;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        if (_watching)
        {
            SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
            _watching = false;
        }
    }
}

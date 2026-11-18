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
        var main = dark ? palette.Dark : palette.Light;
        Set(dictionary, "Accent", main);
        Set(dictionary, "AccentSoft", dark ? palette.DarkSoft : palette.LightSoft);
        Set(dictionary, "AccentText", dark ? palette.DarkText : palette.LightText);
        Set(dictionary, "ShieldOn", main);
        ApplyChromeTint(dictionary, main, dark);
    }

    // Tints the whole browser chrome with the accent hue: window background, toolbars,
    // panels, inputs, borders and tab states follow the chosen color.
    private static void ApplyChromeTint(ResourceDictionary dictionary, string accentHex, bool dark)
    {
        var (h, s, _) = ToHsl((Color)ColorConverter.ConvertFromString(accentHex));
        if (dark)
        {
            Set(dictionary, "WindowBg", Tint(h, Math.Min(s * 0.30, 0.16), 0.085));
            Set(dictionary, "ChromeBg", Tint(h, Math.Min(s * 0.30, 0.16), 0.115));
            Set(dictionary, "ToolbarBg", Tint(h, Math.Min(s * 0.30, 0.16), 0.115));
            Set(dictionary, "PanelBg", Tint(h, Math.Min(s * 0.30, 0.16), 0.135));
            Set(dictionary, "InputBg", Tint(h, Math.Min(s * 0.32, 0.18), 0.175));
            Set(dictionary, "Border", Tint(h, Math.Min(s * 0.35, 0.22), 0.235));
            Set(dictionary, "ControlHover", Tint(h, Math.Min(s * 0.30, 0.18), 0.175));
            Set(dictionary, "ControlPressed", Tint(h, Math.Min(s * 0.32, 0.20), 0.225));
            Set(dictionary, "TabActiveBg", Tint(h, Math.Min(s * 0.30, 0.18), 0.160));
            Set(dictionary, "TabHoverBg", Tint(h, Math.Min(s * 0.28, 0.16), 0.135));
        }
        else
        {
            Set(dictionary, "WindowBg", Tint(h, Math.Min(s * 0.35, 0.30), 0.965));
            Set(dictionary, "ChromeBg", Tint(h, Math.Min(s * 0.35, 0.30), 0.990));
            Set(dictionary, "ToolbarBg", Tint(h, Math.Min(s * 0.35, 0.30), 0.985));
            Set(dictionary, "PanelBg", Tint(h, Math.Min(s * 0.35, 0.30), 0.995));
            Set(dictionary, "InputBg", Tint(h, Math.Min(s * 0.35, 0.30), 0.955));
            Set(dictionary, "Border", Tint(h, Math.Min(s * 0.35, 0.32), 0.880));
            Set(dictionary, "ControlHover", Tint(h, Math.Min(s * 0.35, 0.30), 0.930));
            Set(dictionary, "ControlPressed", Tint(h, Math.Min(s * 0.35, 0.32), 0.890));
            Set(dictionary, "TabActiveBg", Tint(h, Math.Min(s * 0.35, 0.30), 0.935));
            Set(dictionary, "TabHoverBg", Tint(h, Math.Min(s * 0.35, 0.30), 0.950));
        }
    }

    private static (double H, double S, double L) ToHsl(Color color)
    {
        double r = color.R / 255.0, g = color.G / 255.0, b = color.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        if (Math.Abs(max - min) < 0.0001) return (0, 0, l);
        var d = max - min;
        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r) h = (g - b) / d + (g < b ? 6 : 0);
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        return (h / 6, s, l);
    }

    private static string Tint(double h, double s, double l)
    {
        var color = FromHsl(h, Math.Clamp(s, 0, 1), Math.Clamp(l, 0, 1));
        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }

    private static Color FromHsl(double h, double s, double l)
    {
        if (s <= 0) return Rgb(l, l, l);
        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;
        return Rgb(Hue(p, q, h + 1.0 / 3), Hue(p, q, h), Hue(p, q, h - 1.0 / 3));
    }

    private static double Hue(double p, double q, double t)
    {
        if (t < 0) t += 1;
        if (t > 1) t -= 1;
        if (t < 1.0 / 6) return p + (q - p) * 6 * t;
        if (t < 0.5) return q;
        if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
        return p;
    }

    private static Color Rgb(double r, double g, double b) =>
        Color.FromRgb((byte)Math.Round(r * 255), (byte)Math.Round(g * 255), (byte)Math.Round(b * 255));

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

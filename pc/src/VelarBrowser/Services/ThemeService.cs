using System.Windows;
using Microsoft.Win32;
using ThemeMode = VelarBrowser.Models.ThemeMode;

namespace VelarBrowser.Services;

public sealed class ThemeService : IDisposable
{
    private readonly Application _app;
    private bool _watching;
    private bool _disposed;

    public ThemeService(Application app) => _app = app;

    public ThemeMode Current { get; private set; } = ThemeMode.System;
    public ThemeMode EffectiveMode { get; private set; } = ThemeMode.System;
    public bool IsDark => EffectiveMode == ThemeMode.Dark;
    public event EventHandler? Changed;

    public void Apply(ThemeMode mode)
    {
        Current = mode;
        EffectiveMode = Effective(mode);
        Swap(EffectiveMode == ThemeMode.Dark ? "Themes/Dark.xaml" : "Themes/Light.xaml");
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
        _app.Dispatcher.InvokeAsync(() => Apply(ThemeMode.System));
    }

    private void Swap(string source)
    {
        var dictionary = new ResourceDictionary { Source = new Uri(source, UriKind.Relative) };
        var merged = _app.Resources.MergedDictionaries;
        if (merged.Count > 0) merged[0] = dictionary;
        else merged.Add(dictionary);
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

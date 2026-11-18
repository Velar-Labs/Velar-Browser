using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using Microsoft.Web.WebView2.Core;

namespace VelarBrowser.Views;

public partial class ExtensionWindow : Window
{
    private readonly CoreWebView2Environment _environment;
    private readonly string _url;
    private readonly bool _compact;
    private bool _closing;

    public Action<string>? OpenUrl { get; set; }

    public ExtensionWindow(CoreWebView2Environment environment, string url, string title, bool compact)
    {
        InitializeComponent();
        _environment = environment;
        _url = url;
        _compact = compact;
        Title = title;
        TitleText.Text = title;
        ShowInTaskbar = !compact;
        Width = compact ? 420 : 980;
        Height = compact ? 620 : 720;
        if (compact)
        {
            Width = Math.Min(Width, SystemParameters.WorkArea.Width - 80);
            Height = Math.Min(Height, SystemParameters.WorkArea.Height - 120);
            // Deactivation fires while WPF is already tearing the window down; closing it again
            // from here throws InvalidOperationException.
            Deactivated += (_, _) => CloseIfOpen();
        }
        Closing += (_, _) => _closing = true;
        Loaded += OnLoaded;
    }

    private void CloseIfOpen()
    {
        if (_closing) return;
        _closing = true;
        try { Close(); }
        catch (InvalidOperationException) { }
    }

    public void PlaceNear(FrameworkElement anchor)
    {
        var point = anchor.PointToScreen(new Point(0, anchor.ActualHeight));
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(point.X, area.Left + 8, Math.Max(area.Left + 8, area.Right - Width - 8));
        Top = Math.Clamp(point.Y + 6, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - Height - 8));
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await View.EnsureCoreWebView2Async(_environment);
            var core = View.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.NewWindowRequested += (_, args) =>
            {
                args.Handled = true;
                if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out var uri)) return;
                if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) return;
                OpenUrl?.Invoke(uri.AbsoluteUri);
                if (_compact) CloseIfOpen();
            };
            core.NavigationCompleted += async (_, args) =>
            {
                if (args.IsSuccess && _compact) await FitToContentAsync();
            };
            View.Source = new Uri(_url);
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                       or System.Runtime.InteropServices.COMException
                                       or UriFormatException)
        {
            TitleText.Text = "Não foi possível abrir a extensão";
        }
    }

    private async Task FitToContentAsync()
    {
        try
        {
            await Task.Delay(280);
            // Popup pages often stretch the body to the viewport, so measure the lowest element
            // instead of trusting scrollHeight, which stays at the current window height.
            var raw = await View.CoreWebView2.ExecuteScriptAsync(
                "(function(){var d=document.documentElement,b=document.body;" +
                "var w=Math.ceil(Math.max(d.scrollWidth,b?b.scrollWidth:0));" +
                "var h=Math.ceil(Math.max(d.scrollHeight,b?b.scrollHeight:0));" +
                "var bottom=0;document.querySelectorAll('body *').forEach(function(el){" +
                "var r=el.getBoundingClientRect();if(r.height>0&&r.bottom>bottom)bottom=r.bottom;});" +
                "if(bottom>0)h=Math.ceil(bottom+8);return w+','+h;})()");
            var text = JsonSerializer.Deserialize<string>(raw);
            if (string.IsNullOrWhiteSpace(text)) return;
            var parts = text.Split(',');
            if (parts.Length != 2 || !double.TryParse(parts[0], out var w) || !double.TryParse(parts[1], out var h))
            {
                return;
            }
            var area = SystemParameters.WorkArea;
            Width = Math.Clamp(w + 20, 300, Math.Min(900, area.Width - 80));
            Height = Math.Clamp(h + 40, 180, Math.Min(760, area.Height - 120));
            Left = Math.Clamp(Left, area.Left + 8, Math.Max(area.Left + 8, area.Right - Width - 8));
            Top = Math.Clamp(Top, area.Top + 8, Math.Max(area.Top + 8, area.Bottom - Height - 8));
        }
        catch (Exception ex) when (ex is InvalidOperationException or JsonException)
        {
            // Keep the default popup size when the page reports nothing useful.
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState != MouseButtonState.Pressed) return;
        try { DragMove(); } catch (InvalidOperationException) { }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => CloseIfOpen();
}

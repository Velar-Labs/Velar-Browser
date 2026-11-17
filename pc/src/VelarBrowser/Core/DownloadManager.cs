using System.IO;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.Web.WebView2.Core;
using VelarBrowser.Storage;

namespace VelarBrowser.Core;

public sealed class DownloadItem : INotifyPropertyChanged
{
    private double _progress;
    private string _state = "Baixando";

    public DownloadItem(string fileName, string filePath, Action cancel)
    {
        FileName = fileName;
        FilePath = filePath;
        Cancel = cancel;
    }

    public string FileName { get; }
    public string FilePath { get; }
    public Action Cancel { get; }

    public double Progress
    {
        get => _progress;
        set { _progress = value; OnPropertyChanged(); }
    }

    public string State
    {
        get => _state;
        set { _state = value; OnPropertyChanged(); }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class DownloadManager
{
    public ObservableCollection<DownloadItem> Items { get; } = new();
    public event EventHandler? Changed;

    public void Attach(CoreWebView2 core)
    {
        core.DownloadStarting += OnDownloadStarting;
    }

    private void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var suggested = Path.GetFileName(e.ResultFilePath);
        if (string.IsNullOrWhiteSpace(suggested)) suggested = "download";
        var folder = AppPaths.Downloads;
        Directory.CreateDirectory(folder);
        var target = UniquePath(Path.Combine(folder, suggested));
        e.ResultFilePath = target;
        e.Handled = true;

        var op = e.DownloadOperation;
        var item = new DownloadItem(Path.GetFileName(target), target, () =>
        {
            try { op.Cancel(); } catch { }
        });
        Items.Insert(0, item);
        Changed?.Invoke(this, EventArgs.Empty);

        op.BytesReceivedChanged += (_, _) =>
        {
            item.Progress = op.TotalBytesToReceive is > 0
                ? (double)op.BytesReceived / op.TotalBytesToReceive.Value
                : 0;
        };
        op.StateChanged += (_, _) =>
        {
            item.State = op.State switch
            {
                CoreWebView2DownloadState.InProgress => "Baixando",
                CoreWebView2DownloadState.Completed => "Concluído",
                CoreWebView2DownloadState.Interrupted => "Interrompido",
                _ => op.State.ToString()
            };
        };
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (var i = 1; i < 1000; i++)
        {
            var candidate = Path.Combine(dir, $"{name} ({i}){ext}");
            if (!File.Exists(candidate)) return candidate;
        }
        return path;
    }
}
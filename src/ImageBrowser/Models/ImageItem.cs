using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace ImageBrowser.Models;

public class ImageItem : INotifyPropertyChanged
{
    public string FilePath { get; }
    public string FileName { get; }
    public long FileSizeBytes { get; }
    public DateTime LastWriteTime { get; }
    public DateTime CreationTime { get; }

    private ImageSource? _thumbnail;
    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set
        {
            _thumbnail = value;
            OnPropertyChanged();
        }
    }

    public string DisplaySize => FormatBytes(FileSizeBytes);

    public string DisplayTime => LastWriteTime.ToString("yyyy-MM-dd HH:mm");

    public string Extension => Path.GetExtension(FileName).ToLowerInvariant();

    public string TypeGroup => string.IsNullOrWhiteSpace(Extension) ? "(无扩展名)" : Extension.TrimStart('.').ToUpperInvariant();

    public string DateGroup => LastWriteTime.ToString("yyyy-MM-dd");

    public string SizeGroup => GetSizeGroup(FileSizeBytes);

    public ImageItem(string filePath)
    {
        FilePath = filePath;
        FileName = Path.GetFileName(filePath);
        var fi = new FileInfo(filePath);
        FileSizeBytes = fi.Length;
        LastWriteTime = fi.LastWriteTime;
        CreationTime = fi.CreationTime;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return bytes + " B";
        var kb = bytes / 1024.0;
        if (kb < 1024) return kb.ToString("0.0") + " KB";
        var mb = kb / 1024.0;
        if (mb < 1024) return mb.ToString("0.0") + " MB";
        return (mb / 1024.0).ToString("0.00") + " GB";
    }

    private static string GetSizeGroup(long bytes)
    {
        if (bytes < 100 * 1024) return "小于 100 KB";
        if (bytes < 1024 * 1024) return "100 KB - 1 MB";
        if (bytes < 10L * 1024 * 1024) return "1 MB - 10 MB";
        return "大于 10 MB";
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

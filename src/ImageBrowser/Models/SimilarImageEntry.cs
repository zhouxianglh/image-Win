using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace ImageBrowser.Models;

/// <summary>相似图片分组中的单张图片（含保留标记、分辨率、缩略图等展示信息）。</summary>
public class SimilarImageEntry : INotifyPropertyChanged
{
    public ImageItem Item { get; }

    public string FileName => Item.FileName;
    public string DisplaySize => Item.DisplaySize;
    public string FilePath => Item.FilePath;

    private ImageSource? _thumbnail;
    public ImageSource? Thumbnail
    {
        get => _thumbnail;
        set { _thumbnail = value; OnPropertyChanged(); }
    }

    private string _resolution = "未知";
    public string Resolution
    {
        get => _resolution;
        set { _resolution = value; OnPropertyChanged(); }
    }

    private bool _isKeep;
    public bool IsKeep
    {
        get => _isKeep;
        set { _isKeep = value; OnPropertyChanged(); }
    }

    public SimilarImageEntry(ImageItem item)
    {
        Item = item;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

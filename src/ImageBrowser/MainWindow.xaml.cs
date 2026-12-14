using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using ImageBrowser.Controls;
using ImageBrowser.Models;
using ImageBrowser.Services;
using ImageBrowser.Windows;
using Microsoft.Win32;

namespace ImageBrowser;

public partial class MainWindow : Window
{
    private readonly ObservableCollection<ImageItem> _items = new();
    private string _currentFolder = string.Empty;
    private string _sortKey = "Name";
    private bool _sortAsc = true;
    private string _viewMode = "big";
    private string _groupProperty = string.Empty;
    private CancellationTokenSource? _thumbCts;
    private CancellationTokenSource? _previewCts;
    private readonly SemaphoreSlim _thumbGate = new(4, 4);

    public double ThumbSize
    {
        get => (double)GetValue(ThumbSizeProperty);
        set => SetValue(ThumbSizeProperty, value);
    }

    public static readonly DependencyProperty ThumbSizeProperty =
        DependencyProperty.Register(nameof(ThumbSize), typeof(double), typeof(MainWindow), new PropertyMetadata(96.0));

    public MainWindow()
    {
        InitializeComponent();
        ImageList.ItemsSource = _items;
        ApplyView();
        ApplyPanel();
        SyncMenuChecks();
    }

    protected override void OnClosed(EventArgs e)
    {
        _thumbCts?.Cancel();
        _previewCts?.Cancel();
        base.OnClosed(e);
    }

    // ---------- 视图 / 分组 ----------

    private void ApplyView()
    {
        switch (_viewMode)
        {
            case "detail":
                ImageList.View = (GridView)FindResource("DetailView");
                break;
            case "small":
                ImageList.View = null;
                ImageList.ItemTemplate = (DataTemplate)FindResource("SmallIconTemplate");
                break;
            default:
                ImageList.View = null;
                ImageList.ItemTemplate = (DataTemplate)FindResource("BigIconTemplate");
                break;
        }

        ThumbSizeBar.Visibility = _viewMode == "big" ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyPanel()
    {
        var vertical = !string.IsNullOrEmpty(_groupProperty) || _viewMode == "detail";
        SetItemsPanel(vertical ? typeof(VirtualizingStackPanel) : typeof(WrapPanel));
    }

    private void SetItemsPanel(Type panelType)
    {
        var factory = new FrameworkElementFactory(panelType);
        if (panelType == typeof(VirtualizingStackPanel))
            factory.SetValue(VirtualizingStackPanel.IsVirtualizingProperty, true);
        ImageList.ItemsPanel = new ItemsPanelTemplate(factory);
    }

    private void ApplyGrouping()
    {
        if (CollectionViewSource.GetDefaultView(_items) is ListCollectionView lcv)
        {
            using (lcv.DeferRefresh())
            {
                lcv.GroupDescriptions.Clear();
                if (!string.IsNullOrEmpty(_groupProperty))
                    lcv.GroupDescriptions.Add(new PropertyGroupDescription(_groupProperty));
            }
        }

        ApplyPanel();
        SyncMenuChecks();
    }

    private void OnSortMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string tag)
        {
            _sortKey = tag;
            ReapplySort();
        }
    }

    private void OnSortOrderMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string tag)
        {
            _sortAsc = tag == "Asc";
            ReapplySort();
        }
    }

    private void OnViewMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi && mi.Tag is string tag)
        {
            _viewMode = tag;
            ApplyView();
            ApplyPanel();
            SyncMenuChecks();
        }
    }

    private void OnGroupMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is MenuItem mi)
        {
            _groupProperty = mi.Tag as string ?? string.Empty;
            ApplyGrouping();
        }
    }

    private void SyncMenuChecks()
    {
        if (miSortName == null) return;

        miSortName.IsChecked = _sortKey == "Name";
        miSortTime.IsChecked = _sortKey == "Time";
        miSortSize.IsChecked = _sortKey == "Size";
        miSortCreated.IsChecked = _sortKey == "Created";
        miSortAsc.IsChecked = _sortAsc;
        miSortDesc.IsChecked = !_sortAsc;

        miGroupNone.IsChecked = string.IsNullOrEmpty(_groupProperty);
        miGroupType.IsChecked = _groupProperty == "TypeGroup";
        miGroupDate.IsChecked = _groupProperty == "DateGroup";
        miGroupSize.IsChecked = _groupProperty == "SizeGroup";

        miViewBig.IsChecked = _viewMode == "big";
        miViewSmall.IsChecked = _viewMode == "small";
        miViewDetail.IsChecked = _viewMode == "detail";
    }

    // ---------- 浏览 ----------

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择图片文件夹",
            InitialDirectory = string.IsNullOrWhiteSpace(_currentFolder)
                ? Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)
                : _currentFolder
        };

        if (dlg.ShowDialog() == true)
            LoadFolder(dlg.FolderName);
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentFolder))
            LoadFolder(_currentFolder);
    }

    public void OpenImageFile(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;

        LoadFolder(dir);

        var target = _items.FirstOrDefault(x =>
            string.Equals(x.FilePath, path, StringComparison.OrdinalIgnoreCase));
        if (target != null)
        {
            ImageList.SelectedItem = target;
            ImageList.ScrollIntoView(target);
        }
    }

    private void LoadFolder(string folder)
    {
        _thumbCts?.Cancel();
        _thumbCts = new CancellationTokenSource();
        var token = _thumbCts.Token;

        _currentFolder = folder;
        FolderBox.Text = folder;
        _items.Clear();
        PreviewImage.SetImage(null);
        InfoText.Text = "加载中…";
        StatusText.Text = string.Empty;

        var files = RecursiveBox.IsChecked == true
            ? ImageFileScanner.GetImageFilesRecursive(folder)
            : ImageFileScanner.GetImageFiles(folder);

        var items = files.Select(f => new ImageItem(f)).ToList();
        ApplySort(items);
        foreach (var it in items)
            _items.Add(it);

        StatusText.Text = items.Count == 0
            ? "该文件夹没有可识别的图片"
            : $"共 {items.Count} 张图片";
        if (items.Count == 0)
            InfoText.Text = "该文件夹没有图片";

        _ = Task.Run(() => LoadThumbnails(items, token), token);
    }

    private async Task LoadThumbnails(IEnumerable<ImageItem> items, CancellationToken token)
    {
        foreach (var item in items)
        {
            if (token.IsCancellationRequested) return;
            await _thumbGate.WaitAsync(token);
            _ = Task.Run(() =>
            {
                try
                {
                    var thumb = Imaging.CreateThumbnail(item.FilePath, 96, 96);
                    thumb.Freeze();
                    if (!token.IsCancellationRequested)
                    {
                        Dispatcher.Invoke(() => item.Thumbnail = thumb);
                    }
                }
                catch
                {
                    // 忽略无法解码的文件
                }
                finally
                {
                    _thumbGate.Release();
                }
            }, token);
        }
    }

    private void ReapplySort()
    {
        if (_items.Count == 0)
        {
            SyncMenuChecks();
            return;
        }

        var list = _items.ToList();
        ApplySort(list);
        var selected = ImageList.SelectedItems.Cast<ImageItem>().ToList();
        _items.Clear();
        foreach (var it in list)
            _items.Add(it);
        foreach (var s in selected)
            ImageList.SelectedItems.Add(s);
        SyncMenuChecks();
    }

    private void ApplySort(List<ImageItem> list)
    {
        IOrderedEnumerable<ImageItem> ordered = _sortKey switch
        {
            "Time" => _sortAsc
                ? list.OrderBy(x => x.LastWriteTime)
                : list.OrderByDescending(x => x.LastWriteTime),
            "Size" => _sortAsc
                ? list.OrderBy(x => x.FileSizeBytes)
                : list.OrderByDescending(x => x.FileSizeBytes),
            "Created" => _sortAsc
                ? list.OrderBy(x => x.CreationTime)
                : list.OrderByDescending(x => x.CreationTime),
            _ => _sortAsc
                ? list.OrderBy(x => x.FileName, NaturalComparer.Instance)
                : list.OrderByDescending(x => x.FileName, NaturalComparer.Instance)
        };

        var sorted = ordered.ToList();
        list.Clear();
        list.AddRange(sorted);
    }

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ImageList.SelectedItem is ImageItem item)
            _ = LoadPreviewAsync(item);
    }

    private async Task LoadPreviewAsync(ImageItem item)
    {
        _previewCts?.Cancel();
        var cts = new CancellationTokenSource();
        _previewCts = cts;
        var token = cts.Token;

        try
        {
            var src = await Task.Run(() => Imaging.DecodeScaledFit(item.FilePath, 2048), token);
            if (token.IsCancellationRequested) return;
            PreviewImage.SetImage(src);
            var (w, h) = Imaging.GetDimensions(item.FilePath);
            InfoText.Text = $"{item.FileName}    {w} × {h}    {ImageItem.FormatBytes(item.FileSizeBytes)}    {item.FilePath}";
            InfoText.ToolTip = item.FilePath;
        }
        catch (Exception ex)
        {
            if (token.IsCancellationRequested) return;
            PreviewImage.SetImage(null);
            InfoText.Text = "无法加载图片：" + ex.Message;
        }
    }

    // ---------- 删除 ----------

    private void OnDeleteSelected(object sender, RoutedEventArgs e) => DeleteSelected();

    private void OnListKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Delete)
        {
            DeleteSelected();
            e.Handled = true;
        }
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // 任意视图模式下双击某项：在资源管理器中定位该文件
        var container = ItemsControl.ContainerFromElement(ImageList, e.OriginalSource as DependencyObject) as ListViewItem;
        if (container?.Content is ImageItem item)
            RevealInExplorer(item.FilePath);
    }

    private static void RevealInExplorer(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = "/select,\"" + path + "\"",
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show("无法打开资源管理器：" + ex.Message, "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void DeleteSelected()
    {
        var selected = ImageList.SelectedItems.Cast<ImageItem>().ToList();
        if (selected.Count == 0)
        {
            MessageBox.Show(this, "请先选择要删除的图片。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var r = MessageBox.Show(this, $"确定将 {selected.Count} 个文件移入回收站吗？", "删除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;

        Mouse.OverrideCursor = Cursors.Wait;
        try
        {
            var (ok, fail) = RecycleBin.DeleteMany(selected.Select(x => x.FilePath));
            StatusText.Text = $"已移入回收站 {ok} 个，失败 {fail} 个";
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }

        if (!string.IsNullOrWhiteSpace(_currentFolder))
            LoadFolder(_currentFolder);
    }

    // ---------- 功能入口 ----------

    private void OnBatchCompress(object sender, RoutedEventArgs e) => OpenBatchWindow("压缩 / 转换");

    private void OpenBatchWindow(string title)
    {
        if (_items.Count == 0)
        {
            MessageBox.Show(this, "当前没有图片，请先打开一个图片文件夹。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var selected = ImageList.SelectedItems.Cast<ImageItem>().ToList();
        var win = new BatchProcessWindow(_items.ToList(), selected, _currentFolder, title)
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void OnFindSimilar(object sender, RoutedEventArgs e)
    {
        if (_items.Count < 2)
        {
            MessageBox.Show(this, "至少需要 2 张图片才能查找相似图片。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var win = new SimilarImagesWindow(_items.ToList())
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void OnOrganize(object sender, RoutedEventArgs e)
    {
        var win = new FileOrganizerWindow
        {
            Owner = this
        };
        win.ShowDialog();
    }

    private void OnSetDefault(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociation.Register();
            var r = MessageBox.Show(this,
                "已注册为图片浏览器。\n\nWindows 10/11 出于安全限制，最后一步需要手动完成：\n在随后打开的「默认应用」设置里，把图片格式（如 PNG/JPG）的默认程序选为「图片浏览器」。\n\n现在打开设置？",
                "设置系统默认", MessageBoxButton.YesNo, MessageBoxImage.Information);
            if (r == MessageBoxResult.Yes)
                FileAssociation.OpenDefaultAppsSettings();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "注册失败：" + ex.Message, "设置系统默认",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void OnTogglePreviewBackground(object sender, RoutedEventArgs e)
    {
        PreviewImage.ToggleBackground();
        BgToggleBtn.Content = PreviewImage.IsLightBackground ? "黑色背景" : "白色背景";
    }
}

/// <summary>自然排序：文件名中的数字按数值比较（img2 &lt; img10）。</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y)) return 0;
        if (x is null) return -1;
        if (y is null) return 1;

        var ix = 0;
        var iy = 0;
        while (ix < x.Length && iy < y.Length)
        {
            var cx = x[ix];
            var cy = y[iy];
            if (char.IsDigit(cx) && char.IsDigit(cy))
            {
                var sx = ix;
                var sy = iy;
                while (ix < x.Length && char.IsDigit(x[ix])) ix++;
                while (iy < y.Length && char.IsDigit(y[iy])) iy++;
                var nx = long.Parse(x.AsSpan(sx, ix - sx));
                var ny = long.Parse(y.AsSpan(sy, iy - sy));
                if (nx != ny) return nx.CompareTo(ny);
            }
            else
            {
                var cmp = char.ToUpperInvariant(cx).CompareTo(char.ToUpperInvariant(cy));
                if (cmp != 0) return cmp;
                ix++;
                iy++;
            }
        }

        return (x.Length - ix).CompareTo(y.Length - iy);
    }
}

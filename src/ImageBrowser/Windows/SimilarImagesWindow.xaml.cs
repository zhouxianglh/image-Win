using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ImageBrowser.Models;
using ImageBrowser.Services;

namespace ImageBrowser.Windows;

public partial class SimilarImagesWindow : Window
{
    private readonly List<ImageItem> _all;
    private readonly ObservableCollection<SimilarImageResult> _groups = new();
    private CancellationTokenSource? _cts;
    private SimilarImageResult? _currentGroup;

    public SimilarImagesWindow(List<ImageItem> all)
    {
        InitializeComponent();
        _all = all;
        GroupList.ItemsSource = _groups;
    }

    private async void OnAnalyze(object sender, RoutedEventArgs e)
    {
        var threshold = (int)ThresholdSlider.Value;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        AnalyzeBtn.IsEnabled = false;
        CancelBtn.IsEnabled = true;
        DeleteAllBtn.IsEnabled = false;
        _groups.Clear();
        _currentGroup = null;
        EntryList.ItemsSource = null;
        PreviewImage.SetImage(null);
        ProgressBar.Maximum = _all.Count;
        ProgressBar.Value = 0;
        ProgressText.Text = "正在计算感知哈希…";

        var progress = new Progress<(int Done, int Total)>(p =>
        {
            ProgressBar.Maximum = p.Total;
            ProgressBar.Value = p.Done;
            ProgressText.Text = $"计算感知哈希 {p.Done} / {p.Total}";
        });

        try
        {
            var results = await SimilarImageFinder.FindAsync(_all, threshold, progress, token);
            foreach (var r in results)
                _groups.Add(r);

            DeleteAllBtn.IsEnabled = _groups.Count > 0;
            ProgressText.Text = _groups.Count == 0
                ? "未发现相似图片"
                : $"发现 {_groups.Count} 组相似图片";
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "已取消";
        }
        finally
        {
            AnalyzeBtn.IsEnabled = true;
            CancelBtn.IsEnabled = false;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnClosing(object? sender, CancelEventArgs e) => _cts?.Cancel();

    private void OnGroupSelected(object sender, SelectionChangedEventArgs e)
    {
        _currentGroup = GroupList.SelectedItem as SimilarImageResult;
        ShowGroup(_currentGroup);
    }

    private void ShowGroup(SimilarImageResult? group)
    {
        EntryList.ItemsSource = null;
        PreviewImage.SetImage(null);

        if (group == null) return;

        if (!group.EntriesPrepared)
            PrepareEntries(group);

        EntryList.ItemsSource = group.Entries;
    }

    private void PrepareEntries(SimilarImageResult group)
    {
        group.Entries.Clear();

        var maxPixels = -1;
        var buffer = new List<(SimilarImageEntry entry, int pixels)>();
        foreach (var item in group.Items)
        {
            var entry = new SimilarImageEntry(item);
            var w = 0;
            var h = 0;
            try
            {
                (w, h) = Imaging.GetDimensions(item.FilePath);
            }
            catch
            {
                // 无法读取尺寸
            }

            entry.Resolution = w > 0 && h > 0 ? $"{w} × {h}" : "未知";
            var pixels = w * h;
            buffer.Add((entry, pixels));
            if (pixels > maxPixels) maxPixels = pixels;
        }

        var keeperAssigned = false;
        foreach (var (entry, pixels) in buffer)
        {
            entry.IsKeep = !keeperAssigned && (maxPixels <= 0 || pixels == maxPixels);
            if (entry.IsKeep) keeperAssigned = true;
            group.Entries.Add(entry);
        }

        group.EntriesPrepared = true;
        _ = LoadEntryThumbsAsync(group);
    }

    private async Task LoadEntryThumbsAsync(SimilarImageResult group)
    {
        foreach (var entry in group.Entries.ToList())
        {
            try
            {
                var thumb = await Task.Run(() => Imaging.CreateThumbnail(entry.Item.FilePath, 64, 64));
                entry.Thumbnail = thumb;
            }
            catch
            {
                // 忽略无法解码的图片
            }
        }
    }

    private void OnEntrySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (EntryList.SelectedItem is SimilarImageEntry entry)
            _ = LoadPreviewAsync(entry);
    }

    private async Task LoadPreviewAsync(SimilarImageEntry entry)
    {
        try
        {
            var src = await Task.Run(() => Imaging.DecodeScaledFit(entry.Item.FilePath, 1200));
            PreviewImage.SetImage(src);
        }
        catch
        {
            // 忽略
        }
    }

    private void OnGroupRightClick(object sender, MouseButtonEventArgs e)
    {
        var pos = e.GetPosition(GroupList);
        var element = GroupList.InputHitTest(pos) as DependencyObject;
        while (element != null && element is not ListBoxItem)
            element = VisualTreeHelper.GetParent(element);

        if (element is ListBoxItem item)
        {
            item.IsSelected = true;
            _currentGroup = item.DataContext as SimilarImageResult;
        }
    }

    private void OnEntryDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EntryList.SelectedItem is SimilarImageEntry entry)
            OpenInExplorer(entry.Item);
    }

    private void OnDeleteGroupUnchecked(object sender, RoutedEventArgs e)
    {
        if (_currentGroup == null)
        {
            MessageBox.Show(this, "请先选择一个分组。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var toDelete = _currentGroup.Entries.Where(x => !x.IsKeep).ToList();
        DeleteEntries(toDelete);
    }

    private void OnDeleteAllUnchecked(object sender, RoutedEventArgs e)
    {
        var toDelete = _groups.SelectMany(g => g.Entries).Where(x => !x.IsKeep).ToList();
        DeleteEntries(toDelete);
    }

    private void DeleteEntries(List<SimilarImageEntry> entries)
    {
        if (entries.Count == 0)
        {
            MessageBox.Show(this, "没有要删除的重复项（勾选“保留”的图片不会被删除）。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var r = MessageBox.Show(this, $"确定将 {entries.Count} 个文件移入回收站吗？", "删除",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;

        var deletedItems = new List<ImageItem>();
        Mouse.OverrideCursor = Cursors.Wait;
        int ok = 0, fail = 0;
        try
        {
            foreach (var entry in entries)
            {
                try
                {
                    RecycleBin.Delete(entry.Item.FilePath);
                    ok++;
                    deletedItems.Add(entry.Item);
                }
                catch
                {
                    fail++;
                }
            }
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }

        foreach (var item in deletedItems)
            _all.Remove(item);

        foreach (var g in _groups)
        {
            foreach (var item in deletedItems)
                g.Items.Remove(item);
            g.Entries.Clear();
            g.EntriesPrepared = false;
            g.RefreshSummary();
        }

        for (var i = _groups.Count - 1; i >= 0; i--)
        {
            if (_groups[i].Items.Count < 2)
                _groups.RemoveAt(i);
        }

        ProgressText.Text = $"已移入回收站 {ok} 个，失败 {fail} 个";
        DeleteAllBtn.IsEnabled = _groups.Count > 0;

        var selected = GroupList.SelectedItem as SimilarImageResult;
        if (selected != null)
        {
            _currentGroup = selected;
            ShowGroup(selected);
        }
        else
        {
            _currentGroup = null;
            EntryList.ItemsSource = null;
            PreviewImage.SetImage(null);
        }
    }

    private void OnIgnoreGroup(object sender, RoutedEventArgs e)
    {
        if (_currentGroup == null) return;
        _groups.Remove(_currentGroup);
        _currentGroup = null;
        EntryList.ItemsSource = null;
        PreviewImage.SetImage(null);
        DeleteAllBtn.IsEnabled = _groups.Count > 0;
        ProgressText.Text = _groups.Count == 0 ? "未发现相似图片（或已全部忽略）" : $"剩余 {_groups.Count} 组";
    }

    private static void OpenInExplorer(ImageItem item)
    {
        try
        {
            Process.Start("explorer.exe", $"/select,\"{item.FilePath}\"");
        }
        catch
        {
            // 忽略
        }
    }
}

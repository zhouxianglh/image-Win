using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using ImageBrowser.Models;
using ImageBrowser.Services;
using Microsoft.Win32;

namespace ImageBrowser.Windows;

public partial class FileOrganizerWindow : Window
{
    private readonly ObservableCollection<OrganizeItem> _items = new();
    private CancellationTokenSource? _cts;

    public FileOrganizerWindow()
    {
        InitializeComponent();
        ResultList.ItemsSource = _items;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "选择要整理的目录" };
        if (dlg.ShowDialog() == true)
            FolderBox.Text = dlg.FolderName;
    }

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        var dir = FolderBox.Text.Trim();
        if (string.IsNullOrEmpty(dir) || !System.IO.Directory.Exists(dir))
        {
            MessageBox.Show(this, "请先选择一个存在的目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        await RunScanAsync(dir);
    }

    private async Task RunScanAsync(string dir)
    {
        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _items.Clear();
        ExecuteBtn.IsEnabled = false;
        SummaryText.Text = "正在扫描…";
        ProgressText.Text = "计算文件哈希…";
        ProgressBar.Value = 0;

        IProgress<(int Done, int Total)> progress = new Progress<(int Done, int Total)>(p =>
        {
            ProgressBar.Maximum = p.Total;
            ProgressBar.Value = p.Done;
            ProgressText.Text = $"计算文件哈希 {p.Done} / {p.Total}";
        });

        try
        {
            var items = await Task.Run(() => FileOrganizer.Scan(dir, progress), token);
            foreach (var it in items)
                _items.Add(it);

            var deleteCount = items.Count(x => x.Status == "删除（重复）");
            var renameCount = items.Count(x => x.Status == "重命名");

            if (items.Count == 0)
            {
                SummaryText.Text = "该目录没有需要整理的文件（隐藏文件、链接文件及已符合命名格式的文件已自动跳过）。";
                ProgressText.Text = "无文件";
            }
            else
            {
                SummaryText.Text =
                    $"共 {items.Count} 个文件：将删除重复 {deleteCount} 个、重命名 {renameCount} 个；" +
                    $"命名格式 YYYYMMDDHH-四位流水号.后缀，重名自动顺延。如需跳过某个文件，请勾选该行「跳过」列。";
                ProgressText.Text = "扫描完成";
                ExecuteBtn.IsEnabled = true;
            }
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "已取消";
        }
        catch (Exception ex)
        {
            SummaryText.Text = "扫描失败：" + ex.Message;
            ProgressText.Text = "扫描失败";
        }
    }

    private async void OnExecute(object sender, RoutedEventArgs e)
    {
        var targets = _items
            .Where(x => !x.IsSkip && (x.Status == "删除（重复）" || !string.IsNullOrEmpty(x.NewFileName)))
            .ToList();

        if (targets.Count == 0)
        {
            MessageBox.Show(this, "没有需要处理的文件。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var deleteCount = targets.Count(x => x.Status == "删除（重复）");
        var renameCount = targets.Count - deleteCount;

        var r = MessageBox.Show(this,
            $"即将：\n· 将 {deleteCount} 个重复文件移入回收站\n· 重命名 {renameCount} 个文件\n\n是否继续？",
            "确认整理", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (r != MessageBoxResult.Yes) return;

        _cts?.Cancel();
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        ExecuteBtn.IsEnabled = false;
        ProgressText.Text = "正在整理…";

        try
        {
            var (deleted, renamed, failed) = await Task.Run(() => FileOrganizer.Execute(targets), token);
            ProgressText.Text = $"删除 {deleted}，重命名 {renamed}，失败 {failed}";
            MessageBox.Show(this,
                $"整理完成：\n· 删除重复 {deleted} 个\n· 重命名 {renamed} 个\n· 失败 {failed} 个",
                "完成", MessageBoxButton.OK, MessageBoxImage.Information);

            _items.Clear();
            SummaryText.Text = "整理完成。";
        }
        catch (OperationCanceledException)
        {
            ProgressText.Text = "已取消";
        }
        catch (Exception ex)
        {
            ProgressText.Text = "整理失败";
            MessageBox.Show(this, "整理失败：" + ex.Message, "错误", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            ExecuteBtn.IsEnabled = false;
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e) => _cts?.Cancel();
}

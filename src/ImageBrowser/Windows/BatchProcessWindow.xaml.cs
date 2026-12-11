using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using ImageBrowser.Models;
using ImageBrowser.Services;
using Microsoft.Win32;

namespace ImageBrowser.Windows;

public partial class BatchProcessWindow : Window
{
    private readonly List<ImageItem> _source;
    private readonly List<ImageItem> _selected;
    private readonly string _folder;
    private CancellationTokenSource? _cts;
    private CancellationTokenSource? _estCts;

    public BatchProcessWindow(List<ImageItem> source, List<ImageItem> selected, string folder, string title)
    {
        InitializeComponent();
        _source = source;
        _selected = selected;
        _folder = folder;
        Title = title;

        // 处理范围默认：仅选中图片；无选中时回退到全部
        if (_selected.Count > 0)
            ScopeSelected.IsChecked = true;
        else
        {
            ScopeAll.IsChecked = true;
            ScopeSelected.IsEnabled = false;
        }

        OutputBox.Text = Path.Combine(folder, "输出");

        // 任何参数变化都实时重算输出大小（无需按钮）
        FormatBox.SelectionChanged += (_, _) => RecomputeEstimate();
        QualitySlider.ValueChanged += (_, _) => RecomputeEstimate();
        MaxEdgeBox.TextChanged += (_, _) => RecomputeEstimate();
        ScopeAll.Checked += (_, _) => RecomputeEstimate();
        ScopeSelected.Checked += (_, _) => RecomputeEstimate();

        RecomputeEstimate();
    }

    private List<ImageItem> GetTargets()
    {
        if (ScopeSelected.IsChecked == true && _selected.Count > 0)
            return _selected;
        return _source;
    }

    private void OnBrowse(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog
        {
            Title = "选择输出目录",
            InitialDirectory = string.IsNullOrWhiteSpace(OutputBox.Text) ? _folder : OutputBox.Text
        };
        if (dlg.ShowDialog() == true)
            OutputBox.Text = dlg.FolderName;
    }

    private async void OnStart(object sender, RoutedEventArgs e)
    {
        var targets = GetTargets();
        if (targets.Count == 0)
        {
            MessageBox.Show(this, "没有要处理的图片。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var format = (FormatBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "keep";
        var quality = (int)QualitySlider.Value;
        int maxEdge = 0;
        int.TryParse(MaxEdgeBox.Text.Trim(), out maxEdge);

        var outDir = OutputBox.Text.Trim();
        if (string.IsNullOrEmpty(outDir))
        {
            MessageBox.Show(this, "请选择输出目录。", "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        Directory.CreateDirectory(outDir);

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        StartBtn.IsEnabled = false;
        CancelBtn.IsEnabled = true;
        ProgressBar.Maximum = targets.Count;
        ProgressBar.Value = 0;
        DoneText.Text = "0 / " + targets.Count;

        IProgress<int> progress = new Progress<int>(i =>
        {
            ProgressBar.Value = i;
            DoneText.Text = $"{i} / {targets.Count}";
        });

        try
        {
            var (done, fail) = await Task.Run(() =>
            {
                var d = 0;
                var f = 0;
                for (var i = 0; i < targets.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var it = targets[i];
                    try
                    {
                        var src = Imaging.DecodeFull(it.FilePath);
                        var resized = Imaging.ApplyMaxEdge(src, maxEdge);
                        var ext = ResolveTargetExt(format, it.FilePath);
                        var baseName = Path.GetFileNameWithoutExtension(it.FileName);
                        var outPath = Path.Combine(outDir, baseName + ext);
                        if (string.Equals(outPath, it.FilePath, StringComparison.OrdinalIgnoreCase))
                            outPath = Path.Combine(outDir, baseName + "_out" + ext);
                        Imaging.Save(resized, outPath, format, quality);
                        d++;
                    }
                    catch
                    {
                        f++;
                    }

                    progress.Report(i + 1);
                }

                return (d, f);
            }, token);

            DoneText.Text = $"完成 {done} 个，失败 {fail} 个";
            MessageBox.Show(this, $"处理完成：成功 {done} 个，失败 {fail} 个。\n输出目录：{outDir}",
                "完成", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (OperationCanceledException)
        {
            DoneText.Text = "已取消";
        }
        finally
        {
            StartBtn.IsEnabled = true;
            CancelBtn.IsEnabled = false;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => _cts?.Cancel();

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        _cts?.Cancel();
        _estCts?.Cancel();
    }

    private void RecomputeEstimate()
    {
        _estCts?.Cancel();
        var cts = new CancellationTokenSource();
        _estCts = cts;
        _ = EstimateAsync(cts.Token);
    }

    private async Task EstimateAsync(CancellationToken token)
    {
        var targets = GetTargets();
        if (targets.Count == 0)
        {
            EstimateText.Text = "无可处理图片";
            return;
        }

        var format = (FormatBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "keep";
        var quality = (int)QualitySlider.Value;
        int maxEdge = 0;
        int.TryParse(MaxEdgeBox.Text.Trim(), out maxEdge);

        EstimateText.Text = "估算中…";
        try
        {
            await Task.Delay(250, token);
            var (outBytes, origBytes, done, fail) = await Task.Run(() =>
            {
                long o = 0, g = 0;
                var d = 0;
                var f = 0;
                foreach (var it in targets)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        g += it.FileSizeBytes;
                        var src = Imaging.DecodeFull(it.FilePath);
                        var resized = Imaging.ApplyMaxEdge(src, maxEdge);
                        o += Imaging.GetEncodedSize(resized, it.FilePath, format, quality);
                        d++;
                    }
                    catch
                    {
                        f++;
                    }
                }

                return (o, g, d, f);
            }, token);

            if (done == 0)
            {
                EstimateText.Text = "估算失败：没有可处理的图片。";
            }
            else
            {
                var save = origBytes > 0 ? (1.0 - (double)outBytes / origBytes) * 100.0 : 0.0;
                var extra = fail > 0 ? $"（{fail} 张无法读取）" : string.Empty;
                EstimateText.Text =
                    $"预计输出约 {ImageItem.FormatBytes(outBytes)}（{done} 张），" +
                    $"原图共 {ImageItem.FormatBytes(origBytes)}，约节省 {save:0}%{extra}";
            }
        }
        catch (OperationCanceledException)
        {
            // 参数又变了，旧估算作废
        }
        catch
        {
            // 估算失败静默处理
        }
    }

    private static string ResolveTargetExt(string format, string path)
    {
        if (format == "keep")
        {
            var e = Path.GetExtension(path);
            return string.IsNullOrEmpty(e) ? ".png" : e;
        }

        return "." + format;
    }
}

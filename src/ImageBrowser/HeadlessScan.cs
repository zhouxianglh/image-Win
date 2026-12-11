using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using ImageBrowser.Models;
using ImageBrowser.Services;

namespace ImageBrowser;

/// <summary>
/// 无界面扫描：对真实文件夹执行“扫描 -> pHash -> 相似图片分组”。
/// 以 `ImageBrowser.exe --scan &lt;folder&gt;` 运行，结果写入 %TEMP%\ImageBrowser_scan.log。
/// </summary>
public static class HeadlessScan
{
    public static (bool ok, string log) Run(string folder)
    {
        var sb = new StringBuilder();
        try
        {
            sb.AppendLine("folder: " + folder);
            if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            {
                sb.AppendLine("folder not found");
                return (false, sb.ToString());
            }

            var files = ImageFileScanner.GetImageFiles(folder);
            sb.AppendLine("images found: " + files.Count);
            var items = files.Select(f => new ImageItem(f)).ToList();

            var hashed = 0;
            var sw = Stopwatch.StartNew();
            foreach (var it in items)
            {
                try
                {
                    _ = PerceptualHash.ComputePHash(it.FilePath);
                    hashed++;
                }
                catch (Exception ex)
                {
                    sb.AppendLine($"hash fail: {it.FileName} — {ex.Message}");
                }
            }

            sw.Stop();
            sb.AppendLine($"hashed {hashed}/{items.Count} in {sw.ElapsedMilliseconds} ms");

            var groups = SimilarImageFinder.FindSync(items, 10, null, CancellationToken.None);
            sb.AppendLine($"similar groups (threshold 10): {groups.Count}");
            foreach (var g in groups)
            {
                sb.AppendLine(
                    $"  [{g.Index}] {g.Items.Count} 张, 最大距离 {g.MaxDistance}: " +
                    string.Join(", ", g.Items.Select(x => x.FileName)));
            }

            return (hashed == items.Count, sb.ToString());
        }
        catch (Exception ex)
        {
            sb.AppendLine("SCAN EXCEPTION: " + ex);
            return (false, sb.ToString());
        }
    }
}

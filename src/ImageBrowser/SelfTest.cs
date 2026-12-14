using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ImageBrowser.Models;
using ImageBrowser.Services;
using ImageBrowser.Windows;

namespace ImageBrowser;

/// <summary>
/// 无界面自检：验证图像解码、缩放、格式转换与感知哈希逻辑。
/// 以 `ImageBrowser.exe --selftest` 运行，结果写入 %TEMP%\ImageBrowser_selftest.log。
/// </summary>
public static class SelfTest
{
    public static (bool ok, string log) Run()
    {
        var sb = new StringBuilder();
        var ok = true;
        var dir = Path.Combine(Path.GetTempPath(), "ImageBrowser_selftest_" + Guid.NewGuid().ToString("N"));

        try
        {
            Directory.CreateDirectory(dir);

            // 两张完全相同的图（对角线渐变）与一张结构明显不同的图（水平渐变）
            var a = Path.Combine(dir, "a.png");
            var b = Path.Combine(dir, "b.png");
            var c = Path.Combine(dir, "c.png");
            SaveDiagonal(a, 256, 256);
            SaveDiagonal(b, 256, 256);
            SaveHorizontal(c, 256, 256);

            var h1 = PerceptualHash.ComputePHash(a);
            var h2 = PerceptualHash.ComputePHash(b);
            var h3 = PerceptualHash.ComputePHash(c);
            var d12 = PerceptualHash.HammingDistance(h1, h2);
            var d13 = PerceptualHash.HammingDistance(h1, h3);

            sb.AppendLine($"pHash a = {h1:X16}");
            sb.AppendLine($"pHash b = {h2:X16}");
            sb.AppendLine($"pHash c = {h3:X16}");
            sb.AppendLine($"dist(a, b) = {d12} (expect 0)");
            sb.AppendLine($"dist(a, c) = {d13} (expect large)");

            if (d12 != 0)
            {
                ok = false;
                sb.AppendLine("FAIL: identical images must have distance 0");
            }

            if (d13 < 10)
            {
                ok = false;
                sb.AppendLine("FAIL: structurally different images must have a large distance");
            }

            // 格式转换：PNG -> JPEG
            var src = Imaging.DecodeFull(a);
            var jpg = Path.Combine(dir, "conv.jpg");
            Imaging.Save(src, jpg, "jpg", 80);
            var jpgDecoded = Imaging.DecodeFull(jpg);
            if (jpgDecoded.PixelWidth != 256 || jpgDecoded.PixelHeight != 256)
            {
                ok = false;
                sb.AppendLine("FAIL: format conversion produced wrong dimensions");
            }
            else
            {
                sb.AppendLine("Format conversion OK (png -> jpg)");
            }

            // 缩放
            var resized = Imaging.ApplyMaxEdge(src, 128);
            if (resized.PixelWidth != 128 || resized.PixelHeight != 128)
            {
                ok = false;
                sb.AppendLine("FAIL: resize produced wrong dimensions");
            }
            else
            {
                sb.AppendLine("Resize OK (256 -> 128)");
            }

            // 缩略图
            var thumb = Imaging.CreateThumbnail(a, 64, 64);
            if (thumb.PixelWidth > 64 || thumb.PixelHeight > 64)
            {
                ok = false;
                sb.AppendLine("FAIL: thumbnail too large");
            }
            else
            {
                sb.AppendLine("Thumbnail OK");
            }

            // 输出大小估算：估算值与实际写盘字节数应一致
            var estSize = Imaging.GetEncodedSize(src, a, "jpg", 80);
            var estFile = Path.Combine(dir, "est.jpg");
            Imaging.Save(src, estFile, "jpg", 80);
            var actualSize = new FileInfo(estFile).Length;
            if (estSize <= 0 || estSize != actualSize)
            {
                ok = false;
                sb.AppendLine($"FAIL: size estimation mismatch (est {estSize}, actual {actualSize})");
            }
            else
            {
                sb.AppendLine($"Size estimation OK ({estSize} bytes == actual)");
            }

            // 尺寸读取（仅读文件头，供相似图窗口显示分辨率）
            var (dw, dh) = Imaging.GetDimensions(a);
            if (dw != 256 || dh != 256)
            {
                ok = false;
                sb.AppendLine($"FAIL: GetDimensions returned {dw}x{dh} instead of 256x256");
            }
            else
            {
                sb.AppendLine("GetDimensions OK");
            }

            // 分组字段与相似项模型
            var item = new ImageItem(a);
            if (string.IsNullOrEmpty(item.TypeGroup) || string.IsNullOrEmpty(item.DateGroup) || string.IsNullOrEmpty(item.SizeGroup))
            {
                ok = false;
                sb.AppendLine("FAIL: ImageItem group properties are empty");
            }

            var entry = new SimilarImageEntry(item) { Resolution = "256 × 256" };
            var notified = false;
            entry.PropertyChanged += (_, _) => notified = true;
            entry.IsKeep = true;
            if (!entry.IsKeep || !notified || entry.Resolution != "256 × 256")
            {
                ok = false;
                sb.AppendLine("FAIL: SimilarImageEntry property change notification failed");
            }
            else
            {
                sb.AppendLine("SimilarImageEntry model OK");
            }

            // 回收站删除：创建临时文件，删除后应不存在（已移入回收站）
            var recycleFile = Path.Combine(dir, "recycle_test.txt");
            File.WriteAllText(recycleFile, "ImageBrowser selftest recycle bin check");
            RecycleBin.Delete(recycleFile);
            if (File.Exists(recycleFile))
            {
                ok = false;
                sb.AppendLine("FAIL: RecycleBin.Delete did not move file to recycle bin");
            }
            else
            {
                sb.AppendLine("RecycleBin delete OK");
            }

            // 文件整理：全类型支持 + 去重 + 最早时间重命名 + 隐藏/链接/已符合格式排除 + 跳过 + 重名避让 + webp/jfif 后缀
            var orgDir = Path.Combine(dir, "organize");
            Directory.CreateDirectory(orgDir);

            var dup1 = Path.Combine(orgDir, "a.jpg");
            var dup2 = Path.Combine(orgDir, "b.jpg");   // 与 a.jpg 内容相同 -> 重复
            var webp = Path.Combine(orgDir, "c.webp");
            var jfif = Path.Combine(orgDir, "d.jfif");
            var txt = Path.Combine(orgDir, "notes.txt"); // 非图片文件也应参与
            File.WriteAllBytes(dup1, new byte[] { 1, 2, 3, 4, 5 });
            File.WriteAllBytes(dup2, new byte[] { 1, 2, 3, 4, 5 });
            File.WriteAllBytes(webp, new byte[] { 9, 9, 9 });
            File.WriteAllBytes(jfif, new byte[] { 5, 5, 5 });
            File.WriteAllBytes(txt, new byte[] { 7, 8, 9 });

            // webp 创建时间早于修改时间 -> 前缀取较早的创建时间；同时预置一个会与首个目标名冲突的文件
            var oldCreate = new DateTime(2022, 5, 6, 7, 8, 0);
            File.SetCreationTime(webp, oldCreate);
            File.SetLastWriteTime(webp, oldCreate.AddDays(1));
            var clash = Path.Combine(orgDir, "2022050607-0001.jpg");
            File.WriteAllBytes(clash, new byte[] { 0 });

            // 已符合命名格式、但后缀为 jfif 的文件仍应列出并改为 jpg（仅改后缀不转码）
            var conformingJfif = Path.Combine(orgDir, "2026042408-0001.jfif");
            File.WriteAllBytes(conformingJfif, new byte[] { 4, 4, 4 });
            var jfifConformTime = new DateTime(2022, 5, 6, 7, 9, 0);
            File.SetCreationTime(conformingJfif, jfifConformTime);
            File.SetLastWriteTime(conformingJfif, jfifConformTime);

            // 不应参与整理的文件：隐藏文件、快捷方式
            var hidden = Path.Combine(orgDir, "secret.bin");
            File.WriteAllBytes(hidden, new byte[] { 1 });
            File.SetAttributes(hidden, FileAttributes.Hidden);
            var link = Path.Combine(orgDir, "shortcut.lnk");
            File.WriteAllBytes(link, new byte[] { 1 });

            var orgItems = FileOrganizer.Scan(orgDir);

            var pathsInList = orgItems.Select(x => x.FilePath).ToList();
            var excludedOk = !pathsInList.Contains(clash) && !pathsInList.Contains(hidden) && !pathsInList.Contains(link);
            var dupCount = orgItems.Count(x => x.Status == "删除（重复）");     // b.jpg -> 1
            var keepers = orgItems.Where(x => x.Status == "重命名").ToList();  // a.jpg / c.webp / d.jfif / notes.txt / 2026042408-0001.jfif -> 5
            var webpItem = keepers.FirstOrDefault(x => x.FilePath == webp);
            var jfifItem = keepers.FirstOrDefault(x => x.FilePath == jfif);
            var txtItem = keepers.FirstOrDefault(x => x.FilePath == txt);
            var conformingJfifItem = keepers.FirstOrDefault(x => x.FilePath == conformingJfif);
            var nameOk = webpItem != null &&
                         System.Text.RegularExpressions.Regex.IsMatch(webpItem.NewFileName, @"^\d{10}-\d{4}\.jpg$");
            var timePrefixOk = webpItem != null && webpItem.NewFileName.StartsWith("2022050607", StringComparison.Ordinal);
            // clash 已占用 2022050607-0001.jpg，webp 应顺延到 0002
            var clashOk = webpItem != null && webpItem.NewFileName == "2022050607-0002.jpg";
            var txtKeptOk = txtItem != null && !string.IsNullOrEmpty(txtItem.NewFileName);
            var jfifOk = jfifItem != null &&
                         System.Text.RegularExpressions.Regex.IsMatch(jfifItem.NewFileName, @"^\d{10}-\d{4}\.jpg$");
            // 已符合命名格式的 jfif：应列出，且重命名为 .jpg（前缀取较早时间 2022050607，0001 被 clash 占用、0002 归 webp）
            var conformingJfifOk = conformingJfifItem != null &&
                                   conformingJfifItem.NewFileName == "2022050607-0003.jpg";

            if (!excludedOk || dupCount != 1 || keepers.Count != 5 || !nameOk || !timePrefixOk || !clashOk || !jfifOk || !conformingJfifOk || !txtKeptOk)
            {
                ok = false;
                sb.AppendLine($"FAIL: FileOrganizer scan (excludedOk={excludedOk}, dup={dupCount}, keepers={keepers.Count}, nameOk={nameOk}, timePrefixOk={timePrefixOk}, clashOk={clashOk}, jfifOk={jfifOk}, conformingJfifOk={conformingJfifOk}, txtKeptOk={txtKeptOk}, webp={webpItem?.NewFileName}, jfif={jfifItem?.NewFileName}, conformingJfif={conformingJfifItem?.NewFileName})");
            }
            else
            {
                // 勾选跳过 webp：它不应被重命名
                webpItem!.IsSkip = true;
                var (del, ren, fail) = FileOrganizer.Execute(orgItems);
                var remaining = Directory.GetFiles(orgDir).Length;
                var webpStillThere = File.Exists(webp);
                // 删除 1 个重复(b.jpg)、重命名 4 个(a.jpg, notes.txt, d.jfif, 2026042408-0001.jfif)；clash/hidden/link 不动，webp 因跳过不动
                if (del != 1 || ren != 4 || fail != 0 || !webpStillThere || remaining != 8)
                {
                    ok = false;
                    sb.AppendLine($"FAIL: FileOrganizer execute (del={del}, ren={ren}, fail={fail}, webpStill={webpStillThere}, remaining={remaining})");
                }
                else
                {
                    sb.AppendLine("FileOrganizer scan/execute OK");
                }
            }

            // 离屏渲染冒烟测试：验证自定义 ListViewItem 模板（GridViewRowPresenter）确实渲染缩略图与列文字
            try
            {
                var renderItems = new List<ImageItem>
                {
                    new ImageItem(a),
                    new ImageItem(b),
                    new ImageItem(c)
                };
                var (renderOk, renderDetail) = RenderListViewSmoke(renderItems);
                if (!renderOk)
                {
                    ok = false;
                    sb.AppendLine("FAIL: ListView render smoke — " + renderDetail);
                }
                else
                {
                    sb.AppendLine("ListView render smoke OK");
                }
            }
            catch (Exception ex3)
            {
                ok = false;
                sb.AppendLine("LISTVIEW RENDER FAIL: " + ex3);
            }

            // 窗口构建 + 布局冒烟测试（覆盖“点击即闪退”的 XAML 运行时错误）
            try
            {
                var list = new List<ImageItem>
                {
                    new ImageItem(a),
                    new ImageItem(b),
                    new ImageItem(c)
                };

                var mw = new MainWindow();
                mw.Show();
                mw.Close();

                var bw = new BatchProcessWindow(list, list, dir, "自检");
                bw.Show();
                bw.Close();

                var sw = new SimilarImagesWindow(list);
                sw.Show();
                sw.Close();

                var ow = new FileOrganizerWindow();
                ow.Show();
                ow.Close();

                sb.AppendLine("Window construction/layout OK");
            }
            catch (Exception ex2)
            {
                ok = false;
                sb.AppendLine("WINDOW FAIL: " + ex2);
            }
        }
        catch (Exception ex)
        {
            ok = false;
            sb.AppendLine("EXCEPTION: " + ex);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* ignore */ }
        }

        sb.AppendLine(ok ? "SELFTEST OK" : "SELFTEST FAILED");
        return (ok, sb.ToString());
    }

    private static (bool ok, string detail) RenderListViewSmoke(List<ImageItem> items)
    {
        var failures = new List<string>();

        // 程序里缩略图由扫描器填充；这里显式补上，验证模板能渲染缩略图
        foreach (var it in items)
            it.Thumbnail = Imaging.CreateThumbnail(it.FilePath, 64, 64);

        // 图标模式（View=null + ItemTemplate：缩略图 + 文件名）
        try
        {
            var win = CreateOffscreenWindow();
            var lv = new ListView { ItemsSource = items, Width = 860, Height = 560 };
            lv.ItemTemplate = BuildItemTemplate();
            ((Grid)win.Content).Children.Add(lv);
            win.Show();
            win.UpdateLayout();
            PumpDispatcher();

            var texts = new List<string>();
            var images = 0;
            WalkVisual(lv, texts, ref images);

            var okIcons = images >= items.Count && items.All(i => texts.Contains(i.FileName));
            if (!okIcons)
                failures.Add($"icon mode: images={images}/{items.Count}, texts=[{string.Join(",", texts)}]");

            win.Close();
        }
        catch (Exception ex)
        {
            failures.Add("icon mode exception: " + ex);
        }

        // 详细模式（GridView + DisplayMemberBinding 列）
        try
        {
            var win = CreateOffscreenWindow();
            var lv = new ListView { ItemsSource = items, Width = 860, Height = 560 };
            var gv = new GridView();
            gv.Columns.Add(new GridViewColumn
            {
                Header = "文件名",
                Width = 300,
                DisplayMemberBinding = new Binding("FileName")
            });
            lv.View = gv;
            ((Grid)win.Content).Children.Add(lv);
            win.Show();
            win.UpdateLayout();
            PumpDispatcher();

            var texts = new List<string>();
            var images = 0;
            WalkVisual(lv, texts, ref images);

            var okDetail = items.All(i => texts.Contains(i.FileName));
            if (!okDetail)
                failures.Add($"detail mode: texts=[{string.Join(",", texts)}] :: {DiagnoseListView(lv)}");

            // 选中后单元格文字应变为白色（修复“详细视图选中配色刺眼、看不清”）
            lv.SelectedIndex = 0;
            PumpDispatcher();
            var c0 = lv.ItemContainerGenerator.ContainerFromIndex(0) as ListViewItem;
            var cells = new List<TextBlock>();
            if (c0 != null) CollectTextBlocks(c0, cells);
            var nameTb = FindText(cells, items[0].FileName);
            var fg = nameTb?.Foreground as SolidColorBrush;
            if (fg == null || fg.Color != Colors.White)
                failures.Add($"detail selection text not white (fg={(fg == null ? "null" : fg.Color.ToString())})");

            win.Close();
        }
        catch (Exception ex)
        {
            failures.Add("detail mode exception: " + ex);
        }

        return (failures.Count == 0, string.Join(" | ", failures));
    }

    private static Window CreateOffscreenWindow() => new Window
    {
        Width = 900,
        Height = 600,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        ShowInTaskbar = false,
        Content = new Grid()
    };

    private static DataTemplate BuildItemTemplate()
    {
        var panel = new FrameworkElementFactory(typeof(StackPanel));
        panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

        var img = new FrameworkElementFactory(typeof(Image));
        img.SetBinding(Image.SourceProperty, new Binding("Thumbnail"));
        img.SetValue(Image.WidthProperty, 64.0);
        img.SetValue(Image.HeightProperty, 64.0);
        img.SetValue(RenderOptions.BitmapScalingModeProperty, BitmapScalingMode.Fant);
        panel.AppendChild(img);

        var txt = new FrameworkElementFactory(typeof(TextBlock));
        txt.SetBinding(TextBlock.TextProperty, new Binding("FileName"));
        txt.SetValue(TextBlock.MarginProperty, new Thickness(8, 0, 0, 0));
        panel.AppendChild(txt);

        return new DataTemplate(typeof(ImageItem)) { VisualTree = panel };
    }

    private static string DiagnoseListView(ListView lv)
    {
        var sb = new StringBuilder();

        var foundRes = Application.Current.TryFindResource(GridView.GridViewItemContainerStyleKey);
        sb.Append($"styleResFound={foundRes != null}({(foundRes?.GetType().Name ?? "null")}); ");

        var dskProp = typeof(FrameworkElement).GetProperty("DefaultStyleKey",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);

        for (var i = 0; i < lv.Items.Count; i++)
        {
            var container = lv.ItemContainerGenerator.ContainerFromIndex(i) as ListViewItem;
            if (container == null)
            {
                sb.Append($"item{i}:noContainer; ");
                continue;
            }

            var cc = GridView.GetColumnCollection(container);
            var presenters = new List<string>();
            CollectPresenterTypes(container, presenters);
            var dsk = dskProp?.GetValue(container);
            var colInfo = cc != null && cc.Count > 0
                ? $"col[Header={cc[0].Header},DisplayBinding={(cc[0].DisplayMemberBinding != null)},CellTemplate={(cc[0].CellTemplate != null)}]"
                : "col[]";
            sb.Append($"item{i}:dsk={dsk},cols={(cc == null ? "null" : cc.Count.ToString())},{colInfo},presenters=[{string.Join(",", presenters)}]; ");
        }

        return sb.ToString();
    }

    private static void CollectPresenterTypes(DependencyObject root, List<string> presenters)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is GridViewRowPresenter)
                presenters.Add("GridViewRowPresenter");
            if (child is ContentPresenter)
                presenters.Add("ContentPresenter");
            if (child is TextBlock tb && !string.IsNullOrEmpty(tb.Text))
                presenters.Add($"Text({tb.Text})");
            CollectPresenterTypes(child, presenters);
        }
    }

    private static void CollectTextBlocks(DependencyObject root, List<TextBlock> blocks)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb) blocks.Add(tb);
            CollectTextBlocks(child, blocks);
        }
    }

    private static TextBlock? FindText(List<TextBlock> blocks, string text)
    {
        foreach (var b in blocks)
            if (b.Text == text) return b;
        return null;
    }

    private static void WalkVisual(DependencyObject root, List<string> texts, ref int images)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is TextBlock tb && !string.IsNullOrEmpty(tb.Text))
                texts.Add(tb.Text);
            if (child is Image img && img.Source != null)
                images++;
            WalkVisual(child, texts, ref images);
        }
    }

    private static void PumpDispatcher()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static void SaveDiagonal(string path, int w, int h)
    {
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var fx = (double)x / (w - 1);
                var fy = (double)y / (h - 1);
                var t = (fx + fy) / 2.0;
                var b = Lerp(0xAA, 0xEE, t);
                var g = Lerp(0x66, 0xCC, t);
                var r = Lerp(0x33, 0x88, t);
                var idx = (y * w + x) * 4;
                pixels[idx] = b;
                pixels[idx + 1] = g;
                pixels[idx + 2] = r;
                pixels[idx + 3] = 255;
            }
        }

        SavePng(path, w, h, pixels);
    }

    private static void SaveHorizontal(string path, int w, int h)
    {
        var pixels = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                var fx = (double)x / (w - 1);
                var v = Lerp(20, 235, fx);
                var idx = (y * w + x) * 4;
                pixels[idx] = v;
                pixels[idx + 1] = v;
                pixels[idx + 2] = v;
                pixels[idx + 3] = 255;
            }
        }

        SavePng(path, w, h, pixels);
    }

    private static void SavePng(string path, int w, int h, byte[] pixels)
    {
        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private static byte Lerp(byte a, byte b, double t) => (byte)(a + (b - a) * t);
}

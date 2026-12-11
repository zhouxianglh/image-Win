using System;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ImageBrowser.Services;

/// <summary>
/// 图像解码、缩放、格式转换等底层操作。全部基于 WPF 自带编码器，无第三方依赖。
/// 所有返回的 BitmapSource 均已 Freeze，可安全跨线程使用。
/// </summary>
public static class Imaging
{
    /// <summary>完整解码图片（读入内存，不锁定文件）。</summary>
    public static BitmapSource DecodeFull(string path)
    {
        using var ms = new MemoryStream(File.ReadAllBytes(path));
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>按最长边限制解码（节省内存）。maxDim 为最大边长像素。</summary>
    public static BitmapSource DecodeScaledFit(string path, int maxDim)
    {
        var bytes = File.ReadAllBytes(path);
        int w, h;
        using (var ms1 = new MemoryStream(bytes))
        {
            var dec = BitmapDecoder.Create(ms1, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            w = dec.Frames[0].PixelWidth;
            h = dec.Frames[0].PixelHeight;
        }

        using var ms2 = new MemoryStream(bytes);
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms2;
        if (w >= h) bmp.DecodePixelWidth = maxDim;
        else bmp.DecodePixelHeight = maxDim;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    /// <summary>仅读取图像尺寸（不解码像素）。</summary>
    public static (int width, int height) GetDimensions(string path)
    {
        using var fs = File.OpenRead(path);
        var dec = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var f = dec.Frames[0];
        return (f.PixelWidth, f.PixelHeight);
    }

    /// <summary>生成保持纵横比、且不超过 maxW×maxH 的缩略图。</summary>
    public static BitmapSource CreateThumbnail(string path, int maxW, int maxH)
    {
        var src = DecodeScaledFit(path, 256);
        var scale = Math.Min((double)maxW / src.PixelWidth, (double)maxH / src.PixelHeight);
        if (scale >= 1.0) return ToBgra(src);
        var tw = Math.Max(1, (int)(src.PixelWidth * scale));
        var th = Math.Max(1, (int)(src.PixelHeight * scale));
        return Resample(src, tw, th);
    }

    /// <summary>若最长边超过 maxEdge 则等比缩小（maxEdge &lt;= 0 表示不缩放）。</summary>
    public static BitmapSource ApplyMaxEdge(BitmapSource src, int maxEdge)
    {
        if (maxEdge <= 0) return src;
        var w = src.PixelWidth;
        var h = src.PixelHeight;
        var m = Math.Max(w, h);
        if (m <= maxEdge) return src;
        var scale = (double)maxEdge / m;
        var tw = Math.Max(1, (int)(w * scale));
        var th = Math.Max(1, (int)(h * scale));
        return Resample(src, tw, th);
    }

    /// <summary>将源图重新采样为指定尺寸（Bgra32，面积平均，DPI 无关）。</summary>
    public static BitmapSource Resample(BitmapSource src, int tw, int th)
    {
        var bgra = ToBgra(src);
        var sw = bgra.PixelWidth;
        var sh = bgra.PixelHeight;
        var sStride = sw * 4;
        var sbuf = new byte[sStride * sh];
        bgra.CopyPixels(sbuf, sStride, 0);

        var dStride = tw * 4;
        var dbuf = new byte[dStride * th];

        for (var y = 0; y < th; y++)
        {
            var sy0 = y * sh / th;
            var sy1 = Math.Max(sy0 + 1, (y + 1) * sh / th);
            for (var x = 0; x < tw; x++)
            {
                var sx0 = x * sw / tw;
                var sx1 = Math.Max(sx0 + 1, (x + 1) * sw / tw);
                long b = 0, g = 0, r = 0;
                var cnt = 0;
                for (var yy = sy0; yy < sy1; yy++)
                {
                    for (var xx = sx0; xx < sx1; xx++)
                    {
                        var idx = yy * sStride + xx * 4;
                        b += sbuf[idx];
                        g += sbuf[idx + 1];
                        r += sbuf[idx + 2];
                        cnt++;
                    }
                }

                var di = y * dStride + x * 4;
                dbuf[di] = (byte)(b / cnt);
                dbuf[di + 1] = (byte)(g / cnt);
                dbuf[di + 2] = (byte)(r / cnt);
                dbuf[di + 3] = 255;
            }
        }

        var result = BitmapSource.Create(tw, th, 96, 96, PixelFormats.Bgra32, null, dbuf, dStride);
        result.Freeze();
        return result;
    }

    /// <summary>将源图重新采样为 outW×outH 的灰度字节数组（面积平均 + 亮度）。</summary>
    public static byte[] ToGrayArray(BitmapSource src, int outW, int outH)
    {
        var bgra = ToBgra(src);
        var sw = bgra.PixelWidth;
        var sh = bgra.PixelHeight;
        var stride = sw * 4;
        var buf = new byte[stride * sh];
        bgra.CopyPixels(buf, stride, 0);

        var gray = new byte[outW * outH];
        for (var y = 0; y < outH; y++)
        {
            var sy0 = y * sh / outH;
            var sy1 = Math.Max(sy0 + 1, (y + 1) * sh / outH);
            for (var x = 0; x < outW; x++)
            {
                var sx0 = x * sw / outW;
                var sx1 = Math.Max(sx0 + 1, (x + 1) * sw / outW);
                long sum = 0;
                var cnt = 0;
                for (var yy = sy0; yy < sy1; yy++)
                {
                    for (var xx = sx0; xx < sx1; xx++)
                    {
                        var idx = yy * stride + xx * 4;
                        var b = buf[idx];
                        var g = buf[idx + 1];
                        var r = buf[idx + 2];
                        sum += (r * 299 + g * 587 + b * 114) / 1000;
                        cnt++;
                    }
                }

                gray[y * outW + x] = (byte)(sum / cnt);
            }
        }

        return gray;
    }

    /// <summary>按输出路径的扩展名或 format 保存图像；quality 仅对 JPEG 生效。</summary>
    public static void Save(BitmapSource src, string path, string formatOrExt, int quality)
    {
        var ext = ResolveExt(formatOrExt, Path.GetExtension(path));
        var encoder = CreateEncoder(src, ext, quality);
        using var fs = File.Create(path);
        encoder.Save(fs);
    }

    /// <summary>计算按给定格式/质量编码后的字节数（不写盘，用于估算输出大小）。</summary>
    public static long GetEncodedSize(BitmapSource src, string sourcePath, string formatOrExt, int quality)
    {
        var ext = ResolveExt(formatOrExt, Path.GetExtension(sourcePath));
        var encoder = CreateEncoder(src, ext, quality);
        using var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.Length;
    }

    private static string ResolveExt(string formatOrExt, string? fallbackExt)
    {
        if (formatOrExt.Equals("keep", StringComparison.OrdinalIgnoreCase))
        {
            var e = (fallbackExt ?? ".png").ToLowerInvariant();
            return string.IsNullOrEmpty(e) ? ".png" : (e.StartsWith('.') ? e : "." + e);
        }

        return "." + formatOrExt.TrimStart('.').ToLowerInvariant();
    }

    private static BitmapEncoder CreateEncoder(BitmapSource src, string ext, int quality)
    {
        BitmapEncoder encoder = ext switch
        {
            ".jpg" or ".jpeg" => new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 1, 100) },
            ".png" => new PngBitmapEncoder(),
            ".bmp" => new BmpBitmapEncoder(),
            ".tif" or ".tiff" => new TiffBitmapEncoder(),
            ".gif" => new GifBitmapEncoder(),
            _ => new PngBitmapEncoder()
        };

        BitmapSource toEncode = src;
        if (encoder is JpegBitmapEncoder)
        {
            // JPEG 不支持 alpha 通道
            toEncode = ToBgr24(src);
        }

        encoder.Frames.Add(BitmapFrame.Create(toEncode));
        return encoder;
    }

    public static BitmapSource ToBgra(BitmapSource src)
    {
        if (src.Format == PixelFormats.Bgra32) return src;
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
        conv.Freeze();
        return conv;
    }

    public static BitmapSource ToBgr24(BitmapSource src)
    {
        if (src.Format == PixelFormats.Bgr24) return src;
        var conv = new FormatConvertedBitmap(src, PixelFormats.Bgr24, null, 0);
        conv.Freeze();
        return conv;
    }
}

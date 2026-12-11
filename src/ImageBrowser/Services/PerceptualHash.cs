using System;
using System.Linq;
using System.Numerics;

namespace ImageBrowser.Services;

/// <summary>
/// 感知哈希（Perceptual Hash）实现，返回 64 位整数，用汉明距离衡量相似度。
/// 提供三种算法：pHash（DCT，默认推荐）、aHash（均值）、dHash（差值）。
/// </summary>
public static class PerceptualHash
{
    /// <summary>
    /// pHash：缩放到 32×32 灰度 -> 二维 DCT -> 取左上 8×8 低频系数（去掉 DC）-> 与中位数比较。
    /// </summary>
    public static ulong ComputePHash(string path)
    {
        var src = Imaging.DecodeScaledFit(path, 96);
        var gray = Imaging.ToGrayArray(src, 32, 32);
        var dct = Dct2(gray, 32, 32);

        var coeffs = new double[64];
        var idx = 0;
        for (var i = 0; i < 8; i++)
        {
            for (var j = 0; j < 8; j++)
            {
                coeffs[idx++] = dct[i, j];
            }
        }

        var median = Median(coeffs.Skip(1).ToArray());

        ulong hash = 0;
        for (var k = 1; k < 64; k++)
        {
            if (coeffs[k] > median)
                hash |= 1UL << (k - 1);
        }

        return hash;
    }

    /// <summary>aHash：缩放到 8×8 灰度，与平均亮度比较。</summary>
    public static ulong ComputeAHash(string path)
    {
        var src = Imaging.DecodeScaledFit(path, 64);
        var gray = Imaging.ToGrayArray(src, 8, 8);
        var avg = gray.Average(b => (double)b);

        ulong hash = 0;
        for (var i = 0; i < 64; i++)
        {
            if (gray[i] > avg)
                hash |= 1UL << i;
        }

        return hash;
    }

    /// <summary>dHash：缩放到 9×8 灰度，比较相邻像素。</summary>
    public static ulong ComputeDHash(string path)
    {
        var src = Imaging.DecodeScaledFit(path, 64);
        var gray = Imaging.ToGrayArray(src, 9, 8);

        ulong hash = 0;
        var bit = 0;
        for (var y = 0; y < 8; y++)
        {
            for (var x = 0; x < 8; x++)
            {
                if (gray[y * 9 + x] > gray[y * 9 + x + 1])
                    hash |= 1UL << bit;
                bit++;
            }
        }

        return hash;
    }

    public static int HammingDistance(ulong a, ulong b) => BitOperations.PopCount(a ^ b);

    /// <summary>可分离二维 DCT-II（不做归一化；后续只与中位数比较，尺度无关）。</summary>
    private static double[,] Dct2(byte[] gray, int n, int m)
    {
        var tmp = new double[n, m];

        for (var y = 0; y < n; y++)
        {
            for (var u = 0; u < m; u++)
            {
                double sum = 0;
                for (var x = 0; x < m; x++)
                {
                    sum += gray[y * m + x] * Math.Cos(Math.PI * (2 * x + 1) * u / (2.0 * m));
                }

                tmp[y, u] = sum;
            }
        }

        var dct = new double[n, m];
        for (var v = 0; v < n; v++)
        {
            for (var x = 0; x < m; x++)
            {
                double sum = 0;
                for (var y = 0; y < n; y++)
                {
                    sum += tmp[y, x] * Math.Cos(Math.PI * (2 * y + 1) * v / (2.0 * n));
                }

                dct[v, x] = sum;
            }
        }

        return dct;
    }

    private static double Median(double[] arr)
    {
        var a = (double[])arr.Clone();
        Array.Sort(a);
        var mid = a.Length / 2;
        return a.Length % 2 == 0 ? (a[mid - 1] + a[mid]) / 2.0 : a[mid];
    }
}

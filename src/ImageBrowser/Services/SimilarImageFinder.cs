using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using ImageBrowser.Models;

namespace ImageBrowser.Services;

/// <summary>一组相似图片的查找结果。</summary>
public class SimilarImageResult : INotifyPropertyChanged
{
    public int Index { get; set; }
    public List<ImageItem> Items { get; } = new();
    public List<SimilarImageEntry> Entries { get; } = new();
    public bool EntriesPrepared { get; set; }
    public int MaxDistance { get; set; }

    private string _summary = string.Empty;
    public string Summary
    {
        get => _summary;
        private set { _summary = value; OnPropertyChanged(); }
    }

    public void RefreshSummary()
        => Summary = $"第 {Index} 组 · {Items.Count} 张 · 最大距离 {MaxDistance}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public static class SimilarImageFinder
{
    /// <summary>同步实现：计算 pHash 并用并查集把汉明距离 ≤ threshold 的图片聚成组。</summary>
    public static List<SimilarImageResult> FindSync(
        List<ImageItem> items,
        int threshold,
        IProgress<(int Done, int Total)>? progress,
        CancellationToken ct)
    {
        var n = items.Count;
        var hashes = new ulong[n];
        var done = 0;

        var po = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount),
            CancellationToken = ct
        };

        Parallel.For(0, n, po, i =>
        {
            ct.ThrowIfCancellationRequested();
            hashes[i] = PerceptualHash.ComputePHash(items[i].FilePath);
            var d = Interlocked.Increment(ref done);
            if (d % 5 == 0 || d == n)
                progress?.Report((d, n));
        });

        // 并查集
        var parent = new int[n];
        for (var i = 0; i < n; i++) parent[i] = i;

        int Find(int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        void Union(int a, int b)
        {
            var ra = Find(a);
            var rb = Find(b);
            if (ra != rb) parent[rb] = ra;
        }

        for (var i = 0; i < n; i++)
        {
            ct.ThrowIfCancellationRequested();
            for (var j = i + 1; j < n; j++)
            {
                if (Find(i) == Find(j)) continue;
                if (PerceptualHash.HammingDistance(hashes[i], hashes[j]) <= threshold)
                    Union(i, j);
            }
        }

        var map = new Dictionary<int, List<int>>();
        for (var i = 0; i < n; i++)
        {
            var r = Find(i);
            if (!map.TryGetValue(r, out var list))
            {
                list = new List<int>();
                map[r] = list;
            }

            list.Add(i);
        }

        var results = new List<SimilarImageResult>();
        foreach (var kv in map)
        {
            if (kv.Value.Count < 2) continue;

            var maxDist = 0;
            for (var a = 0; a < kv.Value.Count; a++)
            {
                for (var b = a + 1; b < kv.Value.Count; b++)
                {
                    maxDist = Math.Max(maxDist, PerceptualHash.HammingDistance(hashes[kv.Value[a]], hashes[kv.Value[b]]));
                }
            }

            var grp = new SimilarImageResult { MaxDistance = maxDist };
            foreach (var idx in kv.Value)
                grp.Items.Add(items[idx]);
            grp.RefreshSummary();
            results.Add(grp);
        }

        results.Sort((a, b) => b.Items.Count.CompareTo(a.Items.Count));
        for (var i = 0; i < results.Count; i++)
            results[i].Index = i + 1;
        return results;
    }

    /// <summary>异步包装：在后台线程执行，供 UI 调用。</summary>
    public static Task<List<SimilarImageResult>> FindAsync(
        List<ImageItem> items,
        int threshold,
        IProgress<(int Done, int Total)>? progress,
        CancellationToken ct)
    {
        return Task.Run(() => FindSync(items, threshold, progress, ct), ct);
    }
}

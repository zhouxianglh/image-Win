using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ImageBrowser.Models;

namespace ImageBrowser.Services;

/// <summary>文件整理：按文件字节哈希去重，并统一重命名为 YYYYMMDDHH-四位流水号.后缀。</summary>
public static class FileOrganizer
{
    /// <summary>已符合命名格式（YYYYMMDDHH-四位流水号.后缀）的文件不再处理。</summary>
    private static readonly Regex ConformingName = new(@"^\d{10}-\d{4}\.", RegexOptions.Compiled);

    /// <summary>快捷方式 / 网址链接等“链接文件”扩展名。</summary>
    private static readonly HashSet<string> LinkExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url"
    };

    /// <summary>仅把后缀改为 jpg、不做转码的扩展名。</summary>
    private static readonly HashSet<string> RenameToJpgExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".webp", ".jfif"
    };

    /// <summary>该文件是否参与整理：排除隐藏文件、链接文件、以及已符合命名格式的文件。</summary>
    public static bool ShouldProcess(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.Hidden) != 0) return false;          // 隐藏文件
            if ((attrs & FileAttributes.ReparsePoint) != 0) return false;    // 符号链接 / 目录联接
            if (LinkExts.Contains(Path.GetExtension(path))) return false;    // 快捷方式 / 网址链接
            if (ConformingName.IsMatch(Path.GetFileName(path)))
            {
                // 已符合 YYYYMMDDHH-四位流水号.后缀；但 jfif/webp 仍需改后缀为 jpg，因此继续参与整理
                return RenameToJpgExts.Contains(Path.GetExtension(path));
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static List<OrganizeItem> Scan(string dir, IProgress<(int Done, int Total)>? progress = null)
    {
        var files = Directory.GetFiles(dir).Where(ShouldProcess).ToList();

        // 当前目录下所有“现存名字”（文件 + 子目录），保证新名字不与任何现存项冲突
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(dir)) reserved.Add(Path.GetFileName(f));
        foreach (var d in Directory.GetDirectories(dir)) reserved.Add(Path.GetFileName(d));

        var all = new List<OrganizeItem>();
        var groups = new Dictionary<string, List<OrganizeItem>>(StringComparer.Ordinal);

        for (var i = 0; i < files.Count; i++)
        {
            var f = files[i];
            progress?.Report((i + 1, files.Count));

            try
            {
                var item = new OrganizeItem
                {
                    FilePath = f,
                    SizeBytes = new FileInfo(f).Length
                };

                var hash = ComputeHash(f);
                if (!groups.TryGetValue(hash, out var list))
                {
                    list = new List<OrganizeItem>();
                    groups[hash] = list;
                }

                list.Add(item);
                all.Add(item);
            }
            catch
            {
                // 无法读取的文件（被占用 / 权限不足等）跳过
            }
        }

        // 每个哈希组保留一个（按文件名取第一个），其余标记为删除（移入回收站）
        var keepers = new List<OrganizeItem>();
        foreach (var kv in groups)
        {
            var ordered = kv.Value.OrderBy(x => x.FileName, StringComparer.OrdinalIgnoreCase).ToList();
            for (var j = 0; j < ordered.Count; j++)
            {
                if (j == 0)
                {
                    ordered[j].Status = "重命名";
                    keepers.Add(ordered[j]);
                }
                else
                {
                    ordered[j].Status = "删除（重复）";
                }
            }
        }

        // 统一重命名：YYYYMMDDHH-四位流水号.后缀（webp/jfif 仅改后缀为 jpg，不转码）
        // 时间前缀取文件「创建时间 / 最后修改时间」中较早的一个；目标名冲突时自动顺延流水号
        var seq = 1;
        foreach (var k in keepers
                     .OrderBy(x => EarliestTime(x.FilePath))
                     .ThenBy(x => x.FileName, StringComparer.OrdinalIgnoreCase))
        {
            var ext = Path.GetExtension(k.FilePath).ToLowerInvariant();
            if (RenameToJpgExts.Contains(ext)) ext = ".jpg";
            var prefix = EarliestTime(k.FilePath).ToString("yyyyMMddHH");

            string name;
            do
            {
                name = $"{prefix}-{seq:D4}{ext}";
                seq++;
            } while (reserved.Contains(name));

            reserved.Add(name);
            k.NewFileName = name;
        }

        return all;
    }

    public static (int Deleted, int Renamed, int Failed) Execute(List<OrganizeItem> items)
    {
        var deleted = 0;
        var renamed = 0;
        var failed = 0;

        foreach (var it in items)
        {
            if (it.IsSkip) continue; // 勾选跳过：不删除也不重命名

            try
            {
                if (it.Status == "删除（重复）")
                {
                    RecycleBin.Delete(it.FilePath);
                    deleted++;
                }
                else if (!string.IsNullOrEmpty(it.NewFileName))
                {
                    var dir = Path.GetDirectoryName(it.FilePath) ?? string.Empty;
                    var target = Path.Combine(dir, it.NewFileName);
                    if (string.Equals(target, it.FilePath, StringComparison.OrdinalIgnoreCase))
                        continue;

                    // 兜底：目标名若已存在（扫描后目录发生变化等），向后找可用名，绝不覆盖
                    if (File.Exists(target))
                        target = FindFreeName(dir, it.NewFileName);

                    File.Move(it.FilePath, target);
                    renamed++;
                }
            }
            catch
            {
                failed++;
            }
        }

        return (deleted, renamed, failed);
    }

    private static string FindFreeName(string dir, string desired)
    {
        var stem = Path.GetFileNameWithoutExtension(desired);
        var ext = Path.GetExtension(desired);
        for (var i = 1; i < 100000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem}_{i}{ext}");
            if (!File.Exists(candidate)) return candidate;
        }

        return Path.Combine(dir, desired);
    }

    private static DateTime EarliestTime(string path)
    {
        var fi = new FileInfo(path);
        var created = fi.CreationTime;
        var modified = fi.LastWriteTime;
        return created < modified ? created : modified;
    }

    private static string ComputeHash(string path)
    {
        using var sha = SHA256.Create();
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(sha.ComputeHash(fs));
    }
}

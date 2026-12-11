using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ImageBrowser.Services;

public static class ImageFileScanner
{
    public static readonly string[] Extensions =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff", ".ico", ".jfif", ".webp"
    };

    public static List<string> GetImageFiles(string folder)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return result;

        foreach (var ext in Extensions)
        {
            try
            {
                result.AddRange(Directory.EnumerateFiles(folder, "*" + ext, SearchOption.TopDirectoryOnly));
            }
            catch
            {
                // 忽略无权限等错误
            }
        }

        return result;
    }

    public static List<string> GetImageFilesRecursive(string folder)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return result;

        var stack = new Stack<string>();
        stack.Push(folder);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                    stack.Push(sub);
            }
            catch
            {
                // 忽略无权限子目录
            }

            foreach (var ext in Extensions)
            {
                try
                {
                    result.AddRange(Directory.EnumerateFiles(dir, "*" + ext, SearchOption.TopDirectoryOnly));
                }
                catch
                {
                    // 忽略
                }
            }
        }

        return result;
    }
}

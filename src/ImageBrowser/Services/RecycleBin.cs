using System.Collections.Generic;
using Microsoft.VisualBasic.FileIO;

namespace ImageBrowser.Services;

/// <summary>将文件移入 Windows 回收站（可恢复，不直接永久删除）。</summary>
public static class RecycleBin
{
    public static void Delete(string path)
    {
        FileSystem.DeleteFile(path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin);
    }

    public static (int ok, int fail) DeleteMany(IEnumerable<string> paths)
    {
        var ok = 0;
        var fail = 0;
        foreach (var p in paths)
        {
            try
            {
                Delete(p);
                ok++;
            }
            catch
            {
                fail++;
            }
        }

        return (ok, fail);
    }
}

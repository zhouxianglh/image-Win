using System.Diagnostics;
using Microsoft.Win32;

namespace ImageBrowser.Services;

/// <summary>注册当前程序为图片查看器的候选程序（写入当前用户的注册表，无需管理员权限）。</summary>
public static class FileAssociation
{
    private const string ProgId = "ImageBrowser.Image";

    private static readonly string[] Extensions =
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".ico"
    };

    public static void Register()
    {
        var exe = Environment.ProcessPath ?? string.Empty;
        if (string.IsNullOrEmpty(exe)) return;

        using (var prog = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
        {
            prog.SetValue("", "图片浏览器 图片");
            prog.SetValue("FriendlyAppName", "图片浏览器");
            using (var icon = prog.CreateSubKey("DefaultIcon"))
                icon.SetValue("", $"\"{exe}\",0");
            using (var open = prog.CreateSubKey(@"shell\open\command"))
                open.SetValue("", $"\"{exe}\" \"%1\"");
        }

        foreach (var ext in Extensions)
        {
            using var ek = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids");
            ek.SetValue(ProgId, "");
        }
    }

    public static void OpenDefaultAppsSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true });
        }
        catch
        {
            // 忽略
        }
    }
}

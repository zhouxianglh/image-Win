using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace ImageBrowser;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 隐藏 CLI 模式：自检 / 扫描（显式 Shutdown，不进入 GUI）
        if (e.Args.Contains("--selftest"))
        {
            // 自检会反复 Show/Close 测试窗口，不能让“最后窗口关闭”触发退出
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var (ok, log) = SelfTest.Run();
            WriteLog(log, "ImageBrowser_selftest.log");
            Shutdown(ok ? 0 : 1);
            return;
        }

        var scanIdx = Array.IndexOf(e.Args, "--scan");
        if (scanIdx >= 0)
        {
            var folder = scanIdx + 1 < e.Args.Length ? e.Args[scanIdx + 1] : string.Empty;
            var (ok, log) = HeadlessScan.Run(folder);
            WriteLog(log, "ImageBrowser_scan.log");
            Shutdown(ok ? 0 : 1);
            return;
        }

        // 关闭主窗口即完全退出，不再有常驻后台进程
        ShutdownMode = ShutdownMode.OnMainWindowClose;

        var window = new MainWindow();
        window.Show();

        // 双击图片文件启动：打开所在文件夹并预览该图
        var fileArg = e.Args.FirstOrDefault(a => !a.StartsWith("-") && File.Exists(a));
        if (!string.IsNullOrEmpty(fileArg))
            window.OpenImageFile(Path.GetFullPath(fileArg));
    }

    private static void WriteLog(string log, string fileName)
    {
        try
        {
            File.WriteAllText(Path.Combine(Path.GetTempPath(), fileName), log);
        }
        catch
        {
            // 日志写入失败不影响退出码
        }
    }
}

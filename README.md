# 图片浏览器（ImageBrowser）

Windows 10 / 11 桌面图片管理工具：浏览、批量压缩/转换、相似图片查找、文件整理、双击打开。基于 **Visual Studio 2026 + WPF（.NET 11）**，**零第三方依赖**（图像编解码全部使用 WPF 自带能力），深色界面。

## 下载

从 [Releases](https://github.com/zhouxianglh/image-Win/releases) 下载 `ImageBrowser-win-x64.zip`，解压后运行 `ImageBrowser.exe` 即可（自包含发布，无需安装 .NET）。

## 功能

- **浏览**
  - 左侧缩略图列表 + 右侧大图预览（鼠标滚轮缩放、按住左键拖拽平移）；
  - 大图标 / 小图标 / 详细三种视图，大图标缩略图可在 48～288 像素间连续调节，详细视图含文件路径列；
  - 仿 Windows 资源管理器：右键切换排序、分组与视图；Ctrl / Shift 多选，删除移入回收站；
  - 任意视图双击某项，在资源管理器中定位该文件。
- **压缩 / 转换**
  - 默认仅处理选中图片，输出大小实时估算；
  - 支持 JPEG / PNG / BMP / TIFF / GIF 输出，可调质量与最大边长；
  - WebP 可作为输入并转出（不提供 WebP 输出）。
- **相似图片查找**
  - pHash 感知哈希 + 汉明距离，阈值可调；
  - 默认保留分辨率最高项，支持批量删除重复（移入回收站）与忽略分组。
- **文件整理**
  - 按 SHA-256 字节哈希去重 + 统一重命名为 `YYYYMMDDHH-四位流水号.后缀`；
  - 时间取文件创建时间与最后修改时间中较早者，重名自动顺延；
  - 支持所有文件，自动跳过隐藏文件、链接文件、已符合命名格式的文件；可勾选跳过；
  - `.webp` / `.jfif` 仅改后缀为 `.jpg`，不做转码。
- **文件关联**
  - 一键「设置系统默认」，之后双击图片文件即可用本程序打开。

> 关闭主窗口即完全退出，无常驻后台进程。

## 从源码构建

要求：Windows 10 / 11（x64）+ .NET 11 SDK，或 Visual Studio 2026 的「.NET 桌面开发」工作负载。

```powershell
# 运行
dotnet run --project src\ImageBrowser\ImageBrowser.csproj

# 发布（自包含多文件）
dotnet publish src\ImageBrowser\ImageBrowser.csproj -c Release -r win-x64 --self-contained true
```

> WPF 不建议 `PublishSingleFile` 单文件发布（`DirectWriteForwarder.dll` 等原生库会触发 `BadImageFormatException`），本项目采用「自包含 + 多文件」发布。

## 自检

```powershell
ImageBrowser.exe --selftest            # 无界面自检，日志写入 %TEMP%\ImageBrowser_selftest.log
ImageBrowser.exe --scan "<目录>"       # 扫描目录相似图，日志写入 %TEMP%\ImageBrowser_scan.log
```

## 项目结构

```
ImageBrowser.sln
src\ImageBrowser\
  App.xaml(.cs)              入口（--selftest / --scan、双击文件启动）
  MainWindow.xaml(.cs)       主窗口
  Windows\                   压缩/转换、相似图、文件整理窗口
  Controls\ZoomPreview       滚轮缩放 + 拖拽平移预览控件
  Models\ / Services\        数据模型与业务逻辑
  Themes\DarkTheme.xaml      深色主题
  Assets\                    程序图标
```

## 技术说明

- 目标框架 `net11.0-windows`（`UseWPF`），无 NuGet 依赖；
- 图像解码 / 缩放 / 编码全部基于 WPF 内建 `BitmapImage` / `BitmapDecoder` / `BitmapEncoder`；
- WebP 由系统 WIC 解码（仅作输入），WPF 无内置 WebP 编码器，故不提供 WebP 输出；
- 所有删除操作统一走 Windows 回收站，可恢复。

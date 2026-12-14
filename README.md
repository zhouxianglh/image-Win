# 图片浏览器（ImageBrowser · Tauri 版）

面向 Windows 10/11 x64 的桌面图片工具，使用 **Tauri 2 + Rust** 构建，前端为原生 HTML/CSS/JS（无框架、无打包器），UI 采用 **Photoshop 风格深色主题**。应用图标来自 b-peach。

## 功能

- **浏览**：左侧图片列表 + 右侧大图预览
  - 三种视图：大图标（左下角滑条调节 64–288px）、小图标、详细（含文件路径，点表头排序）
  - 右键菜单：排序（名称/修改时间/创建时间/大小，升/降序）、分组（类型/日期/大小）、视图
  - Ctrl/Shift 多选、Ctrl+A 全选、方向键导航
  - 双击任意项 → 在资源管理器中定位文件
  - Delete / 删除按钮 → 移入**回收站**
  - 可选递归包含子文件夹
- **预览**：滚轮缩放（25%–800%）、左键拖拽平移、**黑/白背景切换**（看透明 PNG 上的深色内容）、信息栏显示文件名/分辨率/大小/完整路径
- **压缩/转换**（合并为一个功能）：
  - 处理范围默认**仅选中图片**（无选中时回退全部）
  - 输出格式：保持原格式 / JPG / PNG / **WebP（无损）** / BMP；JPG 质量、最长边缩放
  - 参数变化**实时估算**输出总大小与节省比例（防抖 + 旧任务自动作废）
- **相似图片查找**：感知哈希 pHash（32×32 DCT）+ 并查集聚组，阈值可调
  - 每组显示缩略图、文件大小、分辨率、完整路径；默认勾选**分辨率最高**的一张保留
  - 删除本组/全部未保留项（回收站）；**忽略此组**（按钮或分组右键）
- **文件整理**：按 SHA-256 字节哈希去重 + 统一重命名 `YYYYMMDDHH-四位流水号.后缀`
  - 时间取**创建/最后修改时间中较早者**（本地时区）
  - `.webp` / `.jfif` 仅改后缀为 `.jpg`，**不转码**；已符合命名格式的 jfif/webp 也会列出
  - 排除隐藏文件、符号链接、`.lnk`/`.url`；符合格式的其他文件不列出
  - 目标名与现存名（含子目录）冲突时自动顺延流水号，绝不覆盖
  - 每项带「跳过」复选框
- **文件关联**：「设置系统默认」注册为图片查看器候选（HKCU，无需管理员），支持双击图片直接打开并定位预览
- **无后台驻留**：关闭窗口即整进程退出

## 构建

前置：Rust（stable MSVC）、Node.js（仅用于 Tauri CLI）、VS C++ 生成工具、WebView2 运行时（Win10/11 一般自带）。

```powershell
npm install                # 安装 @tauri-apps/cli
npm run tauri build -- --no-bundle   # 产出 src-tauri/target/release/ImageBrowser.exe
```

开发调试：`npm run tauri dev`

## 自检

```powershell
ImageBrowser.exe --selftest
# 日志：%TMP%\ImageBrowserTauri_selftest.log，退出码 0 = 全部通过
```

覆盖：图像编解码（JPG/PNG/WebP）、缩略图、pHash 距离、相似分组与最高分辨率保留、
文件整理（去重/jfif与webp改后缀/符合格式仍列出/跳过/重名顺延）。

## 项目结构

```
src/                    前端（原生 HTML/CSS/JS）
  index.html            布局：菜单栏 / 选项栏 / 双栏主区 / 状态栏
  styles.css            Photoshop 深色主题
  app.js                浏览、视图、菜单、选择、预览缩放
  dialogs.js            压缩/转换、相似图片、文件整理对话框
src-tauri/
  src/main.rs           入口、协议注册、退出即整进程结束
  src/commands.rs       Tauri 命令（重活全部在线程池）
  src/protocols.rs      thumb:// 缩略图（内存缓存）、img:// 原图流（TIFF 转 PNG）
  src/imaging.rs        解码 / 缩略图 / 缩放 / 编码
  src/phash.rs          感知哈希（DCT pHash）
  src/similar.rs        并行哈希 + 并查集聚组
  src/organizer.rs      字节哈希去重 + 统一重命名
  src/assoc.rs          文件关联注册（含默认应用候选）
  src/selftest.rs       --selftest 无界面自检
  icons/                应用图标（b-peach）
```

## 技术说明

- 图像编解码全部由 Rust `image` crate 完成；WebP 输出为无损编码
- 缩略图经 `thumb://` 自定义协议按需生成（懒加载 + 内存缓存 + 4 线程并发上限）
- 大图经 `img://` 协议直接流式传输原文件，TIFF 自动转码 PNG
- 删除统一走 `trash` crate（回收站）
- 估算/批处理/相似分析均支持取消，且不阻塞 UI
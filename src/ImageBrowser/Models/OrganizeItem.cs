using System.IO;

namespace ImageBrowser.Models;

/// <summary>文件整理中的单个文件（去重 / 重命名状态）。</summary>
public class OrganizeItem
{
    public string FilePath { get; set; } = string.Empty;

    public string FileName => Path.GetFileName(FilePath);

    public long SizeBytes { get; set; }

    public string DisplaySize => ImageItem.FormatBytes(SizeBytes);

    /// <summary>「重命名」或「删除（重复）」。重复项 NewFileName 为空。</summary>
    public string Status { get; set; } = string.Empty;

    public string NewFileName { get; set; } = string.Empty;

    /// <summary>勾选后跳过，不做任何处理（不删除、不重命名）。</summary>
    public bool IsSkip { get; set; }
}

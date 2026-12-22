namespace NetLens.Kernel.Models;

/// <summary>更新文件动作（主文档 §19 辅助记录）。</summary>
public enum UpdateFileAction
{
    /// <summary>新增文件。</summary>
    Add,

    /// <summary>替换文件。</summary>
    Replace,

    /// <summary>删除文件。</summary>
    Delete,
}

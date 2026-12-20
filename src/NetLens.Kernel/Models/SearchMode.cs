namespace NetLens.Kernel.Models;

/// <summary>搜索匹配模式。</summary>
public enum SearchMode
{
    /// <summary>子串匹配（字节级，ASCII 忽略大小写时按 OrdinalIgnoreCase 语义）。</summary>
    Substring,

    /// <summary>整词匹配（匹配两侧不是字母/数字/下划线）。</summary>
    WholeWord,

    /// <summary>正则表达式（按 UTF-8 文本匹配）。</summary>
    Regex,

    /// <summary>十六进制字节序列匹配（文本为十六进制串，允许空白与冒号/短横分隔）。</summary>
    HexBytes,

    /// <summary>协议字段精确匹配（比较解析出的字段显示值）。</summary>
    ExactField,
}

namespace NetLens.Kernel.Models;

/// <summary>Markdown 报告导出选项。</summary>
/// <param name="IncludeHeaders">是否输出请求头 / 响应头表格（敏感头始终脱敏）。</param>
/// <param name="IncludeBody">是否输出请求体 / 响应体代码块（关闭时只写「未导出」提示）。</param>
/// <param name="MaxBodyBytes">单条正文在报告中展示的最大字节数，超出部分截断并注明原长。</param>
public sealed record MarkdownReportOptions(bool IncludeHeaders = true, bool IncludeBody = true, int MaxBodyBytes = MarkdownReportOptions.DefaultMaxBodyBytes)
{
    /// <summary>单条正文默认展示上限（4 KiB，适合报告阅读）。</summary>
    public const int DefaultMaxBodyBytes = 4096;
}

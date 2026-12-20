namespace NetLens.Kernel.Models;

/// <summary>HAR 导出选项。</summary>
/// <param name="IncludeBodies">是否输出请求/响应正文（关闭时只保留头与元数据）。</param>
/// <param name="MaxBodyBytes">单条消息正文写入的最大字节数，超出部分截断并标记。</param>
public sealed record HarExportOptions(bool IncludeBodies = true, int MaxBodyBytes = 16 * 1024 * 1024);

namespace NetLens.Kernel.Models;

/// <summary>工具条目摘要（M22；只含元数据，不含实现）。</summary>
/// <param name="Id">工具标识。</param>
/// <param name="Family">协议族分组。</param>
/// <param name="Name">展示名称。</param>
/// <param name="Hint">输入提示。</param>
/// <param name="Implemented">是否已实现。</param>
public sealed record ToolboxToolInfo(string Id, string Family, string Name, string Hint, bool Implemented);

/// <summary>工具调用请求。</summary>
public sealed record ToolboxInvokeRequest(string ToolId, string Input);

/// <summary>工具目录契约（M22）。</summary>
public interface IToolboxCatalog
{
    /// <summary>全部工具（顺序即展示顺序）。</summary>
    IReadOnlyList<ToolboxToolInfo> All { get; }

    /// <summary>按标识查找；未找到返回 <c>null</c>。</summary>
    ToolboxToolInfo? Find(string id);
}

/// <summary>工具执行契约（M22；执行失败抛中文 <see cref="FormatException"/>）。</summary>
public interface IToolInvoker
{
    /// <summary>执行一个工具并返回可读结果。</summary>
    ValueTask<string> InvokeAsync(ToolboxInvokeRequest request, CancellationToken ct = default);
}

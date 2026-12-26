namespace NetLens.Modules.Ai;

using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// AI 工具注册表（M13）：登记并调用只读 <see cref="IAiTool"/>；不执行写操作、不联网。
/// 工具名不区分大小写，空名或重复登记返回 <c>false</c>（不覆盖已登记项）。
/// </summary>
public sealed class AiToolRegistry
{
    private readonly Dictionary<string, IAiTool> _tools = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已登记工具（按登记顺序快照）。</summary>
    public IReadOnlyList<IAiTool> Tools => [.. _tools.Values];

    /// <summary>已登记数量。</summary>
    public int Count => _tools.Count;

    /// <summary>登记工具；名称为空或重复返回 <c>false</c>。</summary>
    /// <param name="tool">只读工具实现。</param>
    public bool Register(IAiTool tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (string.IsNullOrWhiteSpace(tool.Name))
        {
            return false;
        }

        return _tools.TryAdd(tool.Name.Trim(), tool);
    }

    /// <summary>按名称取工具（不区分大小写）。</summary>
    /// <param name="name">工具名。</param>
    /// <param name="tool">取到的工具。</param>
    public bool TryGet(string? name, out IAiTool tool)
    {
        if (!string.IsNullOrWhiteSpace(name) && _tools.TryGetValue(name.Trim(), out var found))
        {
            tool = found;
            return true;
        }

        tool = null!;
        return false;
    }

    /// <summary>调用已登记工具；未登记抛出 <see cref="NetLensException"/>（<c>ai.tool_not_found</c>）。</summary>
    /// <param name="name">工具名。</param>
    /// <param name="arguments">入参 JSON。</param>
    /// <param name="ct">取消令牌。</param>
    public ValueTask<JsonElement> InvokeAsync(string name, JsonElement arguments, CancellationToken ct)
    {
        if (!TryGet(name, out var tool))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.tool_not_found", $"AI 工具「{name}」未登记。"));
        }

        return tool.InvokeAsync(arguments, ct);
    }
}

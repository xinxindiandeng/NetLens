namespace NetLens.Services.Toolbox;

using NetLens.Modules.Toolbox;

/// <summary>工具箱工具元数据（服务层视图，应用层不直接引用模块类型）。</summary>
/// <param name="Id">工具标识。</param>
/// <param name="Family">协议族分组。</param>
/// <param name="Name">展示名称。</param>
/// <param name="Hint">输入提示。</param>
/// <param name="Implemented">是否已有本地实现。</param>
public sealed record ToolInfo(string Id, string Family, string Name, string Hint, bool Implemented);

/// <summary>
/// 工具箱服务门面（M22）：应用层经本类访问工具箱模块的工具清单 / 执行 / Hex 格式化，
/// 不直接引用 <c>NetLens.Modules.Toolbox</c> 程序集（依赖方向：应用层 → 服务层 → 模块）。
/// </summary>
public static class ToolboxFacade
{
    /// <summary>列出全部工具声明（含规划中标记）。</summary>
    public static IReadOnlyList<ToolInfo> ListTools() =>
        [.. ProtocolToolCatalog.All.Select(tool => new ToolInfo(tool.Id, tool.Family, tool.Name, tool.Hint, tool.Implemented))];

    /// <summary>执行一个已实现工具。</summary>
    /// <param name="toolId">工具标识。</param>
    /// <param name="input">输入文本。</param>
    public static string Execute(string toolId, string input) => ProtocolToolbox.Execute(toolId, input);

    /// <summary>字节转大写空格分隔 Hex（与工具箱输出格式一致）。</summary>
    /// <param name="bytes">字节。</param>
    public static string ToHex(ReadOnlySpan<byte> bytes) => ProtocolToolbox.ToHex(bytes);
}

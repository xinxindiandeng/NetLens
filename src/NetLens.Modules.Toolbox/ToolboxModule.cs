namespace NetLens.Modules.Toolbox;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Services.Toolbox;

/// <summary>
/// 协议工具箱模块（M22）装配入口：可选懒加载。纯 BCL、无状态，内置 37 项工具声明与本地执行；
/// 调用方经 <see cref="IToolboxCatalog"/> / <see cref="IToolInvoker"/> 访问，不直接依赖实现类。
/// </summary>
public sealed class ToolboxModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "toolbox",
        "协议工具箱（编解码 / 进制 / 哈希 / 压缩 / 时间戳 / 校验）",
        "NetLens.Modules.Toolbox",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 80);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}

/// <summary>工具箱目录适配器（M22）：把既有 <see cref="ProtocolToolCatalog"/> 暴露为内核契约。</summary>
public sealed class ModuleToolboxCatalog : IToolboxCatalog
{
    /// <inheritdoc />
    public IReadOnlyList<ToolboxToolInfo> All { get; } =
    [
        .. ProtocolToolCatalog.All.Select(tool => new ToolboxToolInfo(tool.Id, tool.Family, tool.Name, tool.Hint, tool.Implemented)),
    ];

    /// <inheritdoc />
    public ToolboxToolInfo? Find(string id) =>
        string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(tool => string.Equals(tool.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
}

/// <summary>工具执行适配器（M22）：委托既有无状态实现，失败原样抛中文 <see cref="FormatException"/>。</summary>
public sealed class ModuleToolInvoker : IToolInvoker
{
    /// <inheritdoc />
    public ValueTask<string> InvokeAsync(ToolboxInvokeRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(ProtocolToolbox.Execute(request.ToolId, request.Input ?? string.Empty));
    }
}

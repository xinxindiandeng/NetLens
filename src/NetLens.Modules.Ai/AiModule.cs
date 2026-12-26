namespace NetLens.Modules.Ai;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// AI 助手模块（M13）装配入口：可选懒加载。当前落地 Provider 目录 / OpenAI 兼容 Provider / 只读工具注册表，
/// 以及经服务层组合的脱敏与离线回退；助手引擎、包分析洞察管线与完整工具集仍为后续。
/// </summary>
public sealed class AiModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "ai",
        "AI 助手模块（Provider 与离线回退）",
        "NetLens.Modules.Ai",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 220);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}

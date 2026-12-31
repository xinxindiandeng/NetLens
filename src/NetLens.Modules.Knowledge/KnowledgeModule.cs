namespace NetLens.Modules.Knowledge;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>
/// 包知识助手模块（M18）装配入口：可选懒加载。落地内嵌离线知识库（协议 / 字段 / 常见包 / 故障 /
/// 特性 / 学习路径）、包特性确定性匹配、离线引用式问答与引用校验、知识缺口记录；
/// 知识面板 / 字段悬停 / CLI 命令与 LLM 润色仍为后续。
/// </summary>
public sealed class KnowledgeModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "knowledge",
        "包知识助手（离线知识库 / 特性匹配 / 引用式回答）",
        "NetLens.Modules.Knowledge",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 10240);

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}

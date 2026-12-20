namespace NetLens.Modules.Classification;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;

/// <summary>分类模块装配入口。</summary>
public sealed class ClassificationModule : IModule
{
    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "classification",
        "分类/风险/着色模块",
        "NetLens.Modules.Classification",
        Required: true,
        ModuleLoadTrigger.Startup,
        SizeBudgetKB: 150);

    /// <summary>创建内置分类器列表（协议 → 内容类型 → 安全风险）。</summary>
    public static IReadOnlyList<IClassifier> CreateDefaultClassifiers() =>
    [
        new ProtocolClassifier(),
        new ContentTypeClassifier(),
        new SecurityRiskClassifier(),
    ];

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
}

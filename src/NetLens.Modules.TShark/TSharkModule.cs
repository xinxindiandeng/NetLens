namespace NetLens.Modules.TShark;

using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>
/// TShark 桥接模块装配入口（可选懒加载）：检测本机 tshark，可用时创建未知协议兜底解析器并暴露给组合根注册；
/// 缺失时静默退出（<see cref="Fallback"/> 为 <c>null</c>），不阻断主链路。
/// </summary>
public sealed class TSharkModule : IModule
{
    /// <summary>构造模块并尝试定位 tshark。</summary>
    /// <param name="log">日志接收器（缺省丢弃；仅在兜底执行期写 TSH-2001/TSH-2002）。</param>
    /// <param name="locator">tshark 定位器（缺省按 PATH/常见安装目录查找）。</param>
    /// <param name="runner">子进程运行器（缺省真实 tshark 进程宿主；测试可注入）。</param>
    /// <param name="maxConcurrent">并发 tshark 进程上限（缺省 2）。</param>
    /// <param name="cacheSize">结果 LRU 缓存条数（缺省 2048）。</param>
    public TSharkModule(
        ILogSink? log = null,
        TSharkLocator? locator = null,
        ITSharkProcessRunner? runner = null,
        int maxConcurrent = 2,
        int cacheSize = 2048)
    {
        TSharkPath = (locator ?? new TSharkLocator()).Find();
        if (TSharkPath is not null)
        {
            Fallback = new TSharkFallbackDissector(TSharkPath, runner, log, maxConcurrent, cacheSize);
        }
    }

    /// <inheritdoc />
    public IModuleDescriptor Descriptor { get; } = new ModuleDescriptor(
        "tshark",
        "TShark 桥接模块",
        "NetLens.Modules.TShark",
        Required: false,
        ModuleLoadTrigger.OnFeatureUse,
        SizeBudgetKB: 80);

    /// <summary>检测到的 tshark 完整路径（未检测到为 <c>null</c>）。</summary>
    public string? TSharkPath { get; }

    /// <summary>检测到 tshark 时创建的未知协议兜底解析器；否则为 <c>null</c>。</summary>
    public IFallbackDissector? Fallback { get; }

    /// <inheritdoc />
    public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask StopAsync(CancellationToken ct)
    {
        if (Fallback is IDisposable disposable)
        {
            disposable.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}

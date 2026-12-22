namespace NetLens.Kernel.Scheduling;

/// <summary>模块使用租约（<c>RuntimeSchedulerService.AcquireModuleAsync</c> 返回；引用计数保护卸载，主文档 §3.6.1）。</summary>
public sealed class ModuleLease : IDisposable
{
    private readonly Action<ModuleLease>? _onDispose;
    private int _released;

    /// <summary>创建模块租约（通常由调度服务内部调用）。</summary>
    /// <param name="moduleId">模块 ID。</param>
    /// <param name="onDispose">释放回调（可选）。</param>
    public ModuleLease(string moduleId, Action<ModuleLease>? onDispose = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ModuleId = moduleId;
        _onDispose = onDispose;
    }

    /// <summary>模块 ID。</summary>
    public string ModuleId { get; }

    /// <summary>是否已释放。</summary>
    public bool IsReleased => Volatile.Read(ref _released) != 0;

    /// <summary>释放租约（幂等；归零时若策略 <c>UnloadWhenIdle</c> 则排队温卸载）。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
        {
            return;
        }

        _onDispose?.Invoke(this);
        GC.SuppressFinalize(this);
    }
}

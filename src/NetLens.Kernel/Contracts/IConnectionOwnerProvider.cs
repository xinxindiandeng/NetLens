namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>系统连接表读取契约：把本地 5 元组映射到持有进程 PID（应用定向抓包的归属来源）。</summary>
public interface IConnectionOwnerProvider
{
    /// <summary>读取能力是否可用；不可用时给出面向用户的原因。</summary>
    bool IsAvailable(out string? reason);

    /// <summary>返回当前连接表快照（实现内部可按短 TTL 缓存；失败时返回空列表或上次有效快照，不抛异常）。</summary>
    /// <param name="forceRefresh">为 <c>true</c> 时跳过实现内部缓存立即重读（供过滤层在未命中新连接时重试）。</param>
    IReadOnlyList<ConnectionOwnerEntry> Snapshot(bool forceRefresh = false);
}

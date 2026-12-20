namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>
/// ETW 归属事件源契约（主文档 §21.4.3「ETW 兜底（可选）」）：
/// 用户态实时采集内核网络事件（<c>Microsoft-Windows-Kernel-Network</c> / NT Kernel Logger <c>TcpIp</c> 事件），
/// 为已关闭、在系统连接表快照中查不到的短连接提供“时间窗内 + 5 元组”的归属兜底。
/// </summary>
/// <remarks>
/// 实现约束：
/// <list type="bullet">
/// <item>只在 Npcap 用户态后置过滤路径、且连接表未命中时被查询，不进入每包热路径；</item>
/// <item>采集失败/无管理员权限属于可降级状态：<see cref="Start"/> 返回 <c>false</c> 并给出原因，不得抛异常中断抓包；</item>
/// <item><see cref="DrainEvents"/> 为非阻塞拉取，实现必须有界缓冲，溢出时丢弃最旧/最新事件并计数，不无限增长。</item>
/// </list>
/// </remarks>
public interface IEtwNetworkOwnerSource
{
    /// <summary>ETW 采集能力是否可用（平台、权限、会话冲突等）；不可用时给出面向用户的原因。</summary>
    bool IsAvailable(out string? reason);

    /// <summary>开始采集（创建/挂接实时 ETW 会话）。失败返回 <c>false</c> 并给出原因，不抛异常。</summary>
    bool Start(out string? reason);

    /// <summary>拉取自上次调用以来采集到的事件（非阻塞、有界；无事件时返回空列表）。</summary>
    IReadOnlyList<NetworkOwnerEvent> DrainEvents();

    /// <summary>停止采集并释放内核会话/线程；可重复调用（幂等）。</summary>
    void Stop();
}

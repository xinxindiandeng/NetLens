namespace NetLens.Kernel.Models;

/// <summary>安全门禁环境快照（规划输入；主文档 §3.8.1）。</summary>
/// <param name="IsCapturing">是否正在抓包。</param>
/// <param name="IsProxyRunning">代理是否运行中。</param>
/// <param name="HasPausedBreakpoints">是否存在暂停的断点。</param>
/// <param name="HasPendingIntercepts">是否存在待处理的拦截。</param>
/// <param name="ActiveExports">进行中的导出数。</param>
/// <param name="ActiveSessions">活动会话数。</param>
/// <param name="FreeDiskBytes">可用磁盘字节数。</param>
/// <param name="IsMeteredNetwork">是否计量网络。</param>
/// <param name="IsElevated">是否已提权。</param>
/// <param name="LoadedModules">已加载模块 ID。</param>
public sealed record UpdateEnvironmentSnapshot(
    bool IsCapturing,
    bool IsProxyRunning,
    bool HasPausedBreakpoints,
    bool HasPendingIntercepts,
    int ActiveExports,
    int ActiveSessions,
    long FreeDiskBytes,
    bool IsMeteredNetwork,
    bool IsElevated,
    IReadOnlyList<string> LoadedModules);

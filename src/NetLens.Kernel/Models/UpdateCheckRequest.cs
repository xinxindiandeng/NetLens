namespace NetLens.Kernel.Models;

using NetLens.Kernel.Capabilities;

/// <summary>检查更新入参（主文档 §3.8.1）。</summary>
/// <param name="CurrentVersion">当前宿主版本。</param>
/// <param name="Channel">发布渠道。</param>
/// <param name="Host">宿主形态。</param>
/// <param name="RuntimeIdentifier">运行时标识（RID）。</param>
/// <param name="ForceRefresh">是否跳过缓存强制刷新。</param>
/// <param name="InstalledComponents">已安装组件版本（可空）。</param>
public sealed record UpdateCheckRequest(
    SemanticVersion CurrentVersion,
    ReleaseChannel Channel,
    HostProfile Host,
    string RuntimeIdentifier,
    bool ForceRefresh = false,
    IReadOnlyDictionary<string, string>? InstalledComponents = null);

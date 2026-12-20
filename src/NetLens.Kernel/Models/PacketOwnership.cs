namespace NetLens.Kernel.Models;

/// <summary>单个数据包的进程归属（主文档 §21.1 传输归属；MVP 在用户态按系统连接表解析）。</summary>
/// <param name="AppId">应用身份（由 <see cref="AppIdentityFactory"/> 生成）。</param>
/// <param name="ProcessName">进程可执行文件名（如 <c>chrome.exe</c>）。</param>
/// <param name="Pid">进程 ID。</param>
/// <param name="Path">完整路径（不可得时为 <c>null</c>）。</param>
/// <param name="Source">归属来源（TCP/UDP 连接表等）。</param>
/// <param name="Confidence">归属置信度（连接表命中为 High）。</param>
public sealed record PacketOwnership(
    string AppId,
    string ProcessName,
    int Pid,
    string? Path,
    AppAttributionSource Source,
    AttributionConfidence Confidence);

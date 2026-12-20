namespace NetLens.Kernel.Models;

/// <summary>抓包源打开参数。</summary>
/// <param name="Interfaces">目标接口选择器（实时源必填；离线源忽略）。</param>
/// <param name="BpfFilter">内核 BPF 过滤表达式（可空）。</param>
/// <param name="SnapLen">每包最多捕获字节数。</param>
/// <param name="Promiscuous">是否开启混杂模式。</param>
/// <param name="BufferSizeMB">内核抓包缓冲大小（MB）。</param>
/// <param name="ImmediateMode">是否立即交付包（降低控制台实时显示延迟）。</param>
/// <param name="CaptureLoopback">是否抓取环回流量。</param>
/// <param name="ReadTimeout">读取超时（实时源轮询下限；离线源忽略）。</param>
/// <param name="FilePath">离线抓包文件路径（文件源必填）。</param>
/// <param name="Duration">实时抓包最长时长；<c>null</c> 或非正数表示不按时长停止（由取消令牌控制）。</param>
/// <param name="MaxPackets">实时抓包最大包数；<c>null</c> 或非正数表示不按包数停止。</param>
public sealed record CaptureOpenOptions(
    IReadOnlyList<InterfaceSelector>? Interfaces = null,
    string? BpfFilter = null,
    int SnapLen = 262144,
    bool Promiscuous = true,
    int BufferSizeMB = 128,
    bool ImmediateMode = true,
    bool CaptureLoopback = false,
    TimeSpan? ReadTimeout = null,
    string? FilePath = null,
    TimeSpan? Duration = null,
    long? MaxPackets = null);

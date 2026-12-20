namespace NetLens.Kernel.Models;

/// <summary>抓包源能力声明（差异只体现在能力位与 UI 降级，不扩散为业务分支）。</summary>
public sealed record CaptureCapabilities(
    bool SupportsKernelFilter = false,
    bool SupportsProcessAttribution = false,
    bool SupportsRawInjection = false,
    bool SupportsPayloadInterception = false,
    bool SupportsLengthChange = false,
    bool SupportsPromiscuous = false,
    bool SupportsLoopback = false,
    bool SupportsLivePause = false,
    bool RequiresElevation = false,
    int MaxSnaplen = 262144,
    bool SupportsAppScope = false,
    bool SupportsKernelProcessFilter = false,
    bool SupportsFlowOwnerEvents = false)
{
    /// <summary>离线文件源能力：无实时能力、无需提权。</summary>
    public static CaptureCapabilities OfflineFile { get; } = new(MaxSnaplen: 262144);
}

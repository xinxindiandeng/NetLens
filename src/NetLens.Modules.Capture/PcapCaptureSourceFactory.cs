namespace NetLens.Modules.Capture;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>实时抓包源工厂（Windows Npcap）：探测可用性、声明能力并创建 <see cref="PcapCaptureSource"/>。</summary>
public sealed class PcapCaptureSourceFactory : ICaptureSourceFactory
{
    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.Pcap;

    /// <inheritdoc />
    public bool Supports(CaptureOpenOptions options) =>
        options is not null &&
        string.IsNullOrEmpty(options.FilePath) &&
        options.Interfaces is { Count: > 0 } &&
        !string.IsNullOrWhiteSpace(options.Interfaces[0].Id);

    /// <inheritdoc />
    public bool IsAvailable(out string? reason)
    {
        if (!OperatingSystem.IsWindows())
        {
            reason = "当前版本实时抓包仅支持 Windows（需用户自装 Npcap）；其他系统请使用离线文件导入。";
            return false;
        }

        return PcapNative.IsAvailable(out reason);
    }

    /// <inheritdoc />
    public CaptureCapabilities ProbeCapabilities() => new(
        SupportsKernelFilter: true,
        SupportsProcessAttribution: false,
        SupportsRawInjection: false,
        SupportsPayloadInterception: false,
        SupportsLengthChange: false,
        SupportsPromiscuous: true,
        SupportsLoopback: true,
        SupportsLivePause: false,
        RequiresElevation: true,
        MaxSnaplen: 262144);

    /// <inheritdoc />
    public ICaptureSource Create() => new PcapCaptureSource();
}

namespace NetLens.Modules.Capture;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>离线文件源工厂：支持 pcap / pcapng 文件路径。</summary>
public sealed class FileCaptureSourceFactory : ICaptureSourceFactory
{
    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.File;

    /// <inheritdoc />
    public bool Supports(CaptureOpenOptions options) =>
        options is not null && !string.IsNullOrWhiteSpace(options.FilePath);

    /// <inheritdoc />
    public bool IsAvailable(out string? reason)
    {
        reason = null;
        return true;
    }

    /// <inheritdoc />
    public CaptureCapabilities ProbeCapabilities() => CaptureCapabilities.OfflineFile;

    /// <inheritdoc />
    public ICaptureSource Create() => new FileCaptureSource();
}

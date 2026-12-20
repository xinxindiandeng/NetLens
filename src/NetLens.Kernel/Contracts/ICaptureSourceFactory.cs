namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>抓包源工厂契约：探测可用性与创建源实例。</summary>
public interface ICaptureSourceFactory
{
    /// <summary>源类型。</summary>
    CaptureSourceKind Kind { get; }

    /// <summary>是否支持该打开参数。</summary>
    bool Supports(CaptureOpenOptions options);

    /// <summary>当前环境是否可用（驱动/依赖/权限），不可用时给出原因。</summary>
    bool IsAvailable(out string? reason);

    /// <summary>探测能力声明。</summary>
    CaptureCapabilities ProbeCapabilities();

    /// <summary>创建新的源实例。</summary>
    ICaptureSource Create();
}

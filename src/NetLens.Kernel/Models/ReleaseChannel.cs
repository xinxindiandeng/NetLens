namespace NetLens.Kernel.Models;

/// <summary>发布渠道（主文档 §3.8.1 / §19.2）。</summary>
public enum ReleaseChannel
{
    /// <summary>稳定版（默认）。</summary>
    Stable,

    /// <summary>测试版。</summary>
    Beta,

    /// <summary>每夜版。</summary>
    Nightly,
}

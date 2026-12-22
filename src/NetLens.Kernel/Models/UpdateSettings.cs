namespace NetLens.Kernel.Models;

/// <summary>用户更新设置（持久化；Token 不在此，仅存 <see cref="TokenSecretKey"/>；主文档 §3.8.1）。</summary>
public sealed record UpdateSettings
{
    /// <summary>是否自动检查（默认是）。</summary>
    public bool AutoCheck { get; init; } = true;

    /// <summary>自动检查间隔（默认 24 小时）。</summary>
    public TimeSpan CheckInterval { get; init; } = TimeSpan.FromHours(24);

    /// <summary>发布渠道（默认 Stable）。</summary>
    public ReleaseChannel Channel { get; init; } = ReleaseChannel.Stable;

    /// <summary>是否自动下载（默认否）。</summary>
    public bool AutoDownload { get; init; }

    /// <summary>是否自动应用热插拔（默认否）。</summary>
    public bool AutoApplyHotSwap { get; init; }

    /// <summary>是否退出时应用（默认否）。</summary>
    public bool AutoApplyOnExit { get; init; }

    /// <summary>跳过的版本（可空）。</summary>
    public string? SkippedVersion { get; init; }

    /// <summary>固定版本（可空）。</summary>
    public string? PinnedVersion { get; init; }

    /// <summary>是否允许计量网络下检查/下载（默认否）。</summary>
    public bool UseMeteredNetwork { get; init; }

    /// <summary>镜像基地址（可空）。</summary>
    public string? MirrorBaseUrl { get; init; }

    /// <summary>Token 凭据键名（可空）。</summary>
    public string? TokenSecretKey { get; init; }
}

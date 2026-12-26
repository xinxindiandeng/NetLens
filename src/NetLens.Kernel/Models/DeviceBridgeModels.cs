namespace NetLens.Kernel.Models;

/// <summary>移动 / 桌面设备平台（M11）。</summary>
public enum DevicePlatform
{
    /// <summary>未知。</summary>
    Unknown,

    /// <summary>Windows。</summary>
    Windows,

    /// <summary>macOS。</summary>
    MacOS,

    /// <summary>Linux。</summary>
    Linux,

    /// <summary>iOS。</summary>
    Ios,

    /// <summary>Android。</summary>
    Android,
}

/// <summary>局域网可达端点（手机扫码后访问的地址）。</summary>
public sealed record LanEndpoint(string Address, int Port, string? InterfaceName = null);

/// <summary>配对邀请（二维码载荷 + 局域网端点 + 凭据有效期）。</summary>
public sealed record PairingOffer(
    Guid Id,
    string Token,
    string QrPayload,
    IReadOnlyList<LanEndpoint> Endpoints,
    string FingerprintSha256,
    DateTimeOffset ExpiresAt,
    string PortalUrl);

/// <summary>配对邀请生成选项。</summary>
public sealed record PairingOfferOptions(
    IReadOnlyList<string>? HostAddresses = null,
    int? ProxyPort = null,
    int? TunnelPort = null,
    bool ForVpnTunnel = false,
    bool ForWebConsole = false);

/// <summary>设备注册信息（兑换配对令牌时提交）。</summary>
public sealed record DeviceRegistration(string Name, DevicePlatform Platform, string? Model = null);

/// <summary>已配对设备。</summary>
public sealed record PairedDevice(
    Guid Id,
    string Name,
    DevicePlatform Platform,
    string? Model,
    DateTimeOffset PairedAt,
    DateTimeOffset LastSeenAt);

/// <summary>ADB 代理设置模式。</summary>
public enum AdbProxyMode
{
    /// <summary>adb reverse tcp 端口转发。</summary>
    ReverseTcp,

    /// <summary>全局代理设置。</summary>
    GlobalSetting,
}

/// <summary>ADB 代理设置。</summary>
public sealed record AdbProxyOptions(AdbProxyMode Mode, string Host, int Port);

/// <summary>ADB 代理应用结果（含恢复所需原值）。</summary>
public sealed record AdbProxySetup(bool Enabled, string Serial, AdbProxyMode Mode, string Host, int Port, string? Previous = null);

/// <summary>统一设备注册表条目（在线状态与摘要）。</summary>
public sealed record DeviceEntry(
    Guid Id,
    string Name,
    DevicePlatform Platform,
    string? Model,
    string? Address,
    bool Online,
    DateTimeOffset LastSeen);

/// <summary>配对服务契约（M11）：生成配对邀请、兑换令牌、列出与吊销已配对设备。</summary>
public interface IDevicePairing
{
    /// <summary>生成配对邀请（令牌有效期 10 分钟）。</summary>
    ValueTask<PairingOffer> CreateOfferAsync(PairingOfferOptions? options, CancellationToken ct = default);

    /// <summary>兑换配对令牌；令牌无效 / 过期返回失败。</summary>
    ValueTask<Primitives.Result<PairedDevice>> RedeemAsync(string token, DeviceRegistration registration, CancellationToken ct = default);

    /// <summary>列出已配对设备。</summary>
    ValueTask<IReadOnlyList<PairedDevice>> ListPairedAsync(CancellationToken ct = default);

    /// <summary>吊销已配对设备。</summary>
    ValueTask<bool> RevokeAsync(Guid deviceId, CancellationToken ct = default);
}

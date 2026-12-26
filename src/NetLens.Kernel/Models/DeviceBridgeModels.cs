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

/// <summary>证书门户选项（M11）：监听端口（0 为自动）、是否绑定局域网地址与门户主机名。</summary>
public sealed record PortalOptions(int Port = 0, bool BindLan = true, string HostName = "netlens.local");

/// <summary>证书门户启动结果：监听状态、入口地址、可达端点与支持平台。</summary>
public sealed record PortalInfo(
    bool Running,
    string HostName,
    int Port,
    string BaseUrl,
    IReadOnlyList<LanEndpoint> Endpoints,
    IReadOnlyList<DevicePlatform> SupportedPlatforms,
    string? Note = null);

/// <summary>证书门户按平台生成的可下载配置包。</summary>
public sealed record CertificateBundle(string FileName, string MediaType, byte[] Content);

/// <summary>ADB 命令输出（退出码 + 标准输出 + 标准错误）。</summary>
public sealed record AdbCommandResult(int ExitCode, string StandardOutput, string StandardError)
{
    /// <summary>是否成功（退出码 0）。</summary>
    public bool Succeeded => ExitCode == 0;
}

/// <summary>ADB 设备条目（<c>adb devices -l</c> 的行摘要）。</summary>
public sealed record AdbDevice(string Serial, string State, string? Model = null);

/// <summary>ADB 代理设置结果：ADB 或设备不可用时以结构化原因返回（<see cref="Supported"/> = false）。</summary>
public sealed record AdbProxySetupResult(bool Supported, AdbProxySetup? Setup = null, string? Reason = null);

namespace NetLens.Services.Device;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.DeviceBridge;

/// <summary>
/// 设备服务门面（M11 / §5）：编排配对邀请与兑换、证书门户启停、ADB 代理设置 / 恢复与统一设备列表。
/// 只做参数校验、状态同步与日志落点；具体协议实现位于 <see cref="NetLens.Modules.DeviceBridge"/>。
/// </summary>
public sealed class DeviceService
{
    private readonly IDevicePairing _pairing;
    private readonly CertificatePortalService _portal;
    private readonly AdbDeviceManager _adb;
    private readonly DeviceRegistryService _registry;
    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造设备服务门面。</summary>
    /// <param name="pairing">配对服务。</param>
    /// <param name="portal">证书门户服务。</param>
    /// <param name="adb">ADB 设备代理管理器。</param>
    /// <param name="registry">设备统一注册表。</param>
    /// <param name="log">日志接收器（可空，缺省空日志）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    public DeviceService(
        IDevicePairing pairing,
        CertificatePortalService portal,
        AdbDeviceManager adb,
        DeviceRegistryService registry,
        ILogSink? log = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(pairing);
        ArgumentNullException.ThrowIfNull(portal);
        ArgumentNullException.ThrowIfNull(adb);
        ArgumentNullException.ThrowIfNull(registry);
        _pairing = pairing;
        _portal = portal;
        _adb = adb;
        _registry = registry;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>证书门户服务（供上层查询或直接生成配置包）。</summary>
    public CertificatePortalService Portal => _portal;

    /// <summary>设备统一注册表。</summary>
    public DeviceRegistryService Registry => _registry;

    /// <summary>生成配对邀请（二维码载荷 + 局域网端点 + 有效期）。</summary>
    /// <param name="options">配对选项（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask<Result<PairingOffer>> CreatePairingOfferAsync(PairingOfferOptions? options = null, CancellationToken ct = default)
    {
        var offer = await _pairing.CreateOfferAsync(options, ct).ConfigureAwait(false);
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.DevicePairingActivity, $"设备配对邀请已创建：{offer.Id:N}，端点 {offer.Endpoints.Count} 个。"));
        return Result<PairingOffer>.Success(offer);
    }

    /// <summary>兑换配对令牌并登记到设备注册表（在线）。</summary>
    /// <param name="token">配对令牌。</param>
    /// <param name="registration">设备注册信息。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask<Result<PairedDevice>> RedeemAsync(string token, DeviceRegistration registration, CancellationToken ct = default)
    {
        var redeemed = await _pairing.RedeemAsync(token, registration, ct).ConfigureAwait(false);
        if (!redeemed.IsSuccess)
        {
            return redeemed;
        }

        var device = redeemed.Value!;
        _ = _registry.Register(new DeviceEntry(device.Id, device.Name, device.Platform, device.Model, Address: null, Online: true, LastSeen: device.LastSeenAt));
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.DevicePairingActivity, $"设备配对兑换成功：{device.Name}（{device.Platform}）。"));
        return redeemed;
    }

    /// <summary>列出已配对设备。</summary>
    /// <param name="ct">取消令牌。</param>
    public ValueTask<IReadOnlyList<PairedDevice>> ListPairedAsync(CancellationToken ct = default) => _pairing.ListPairedAsync(ct);

    /// <summary>吊销已配对设备并同步移除注册表条目。</summary>
    /// <param name="deviceId">设备 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> RevokeDeviceAsync(Guid deviceId, CancellationToken ct = default)
    {
        if (!await _pairing.RevokeAsync(deviceId, ct).ConfigureAwait(false))
        {
            return Result.Fail(new ErrorInfo(ErrorKind.NotFound, "device.not_found", $"已配对设备不存在：{deviceId}。"));
        }

        _registry.Remove(deviceId);
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.DevicePairingActivity, $"设备配对已吊销：{deviceId}。"));
        return Result.Ok();
    }

    /// <summary>启动证书门户（生成入口地址与可达端点；HTTP 监听尚未接入）。</summary>
    /// <param name="options">门户选项（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PortalInfo>> StartPortalAsync(PortalOptions? options = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var opts = options ?? new PortalOptions();
        if (opts.Port is < 0 or > 65535)
        {
            return Task.FromResult(Result<PortalInfo>.Failure(new ErrorInfo(ErrorKind.Validation, "device.invalid_port", "门户端口必须在 0–65535 之间（0 表示自动）。")));
        }

        try
        {
            return Task.FromResult(Result<PortalInfo>.Success(_portal.Start(opts)));
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or InvalidOperationException)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.CertificatePortalFailed, $"证书门户启动失败：{ex.Message}"));
            return Task.FromResult(Result<PortalInfo>.Failure(new ErrorInfo(ErrorKind.Internal, "device.portal_failed", ex.Message)));
        }
    }

    /// <summary>停止证书门户。</summary>
    public bool StopPortal()
    {
        var previous = _portal.Stop();
        return previous is not null;
    }

    /// <summary>为指定 ADB 设备启用代理（ReverseTcp 或 GlobalSetting）；ADB 失败时返回结构化结果而非抛异常。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="options">代理选项。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<AdbProxySetupResult>> SetupAdbProxyAsync(string serial, AdbProxyOptions options, CancellationToken ct = default)
    {
        var id = serial?.Trim() ?? string.Empty;
        if (id.Length == 0)
        {
            return Result<AdbProxySetupResult>.Failure(new ErrorInfo(ErrorKind.Validation, "device.invalid_serial", "ADB 设备序列号不能为空。"));
        }

        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.Host))
        {
            return Result<AdbProxySetupResult>.Failure(new ErrorInfo(ErrorKind.Validation, "device.invalid_proxy_options", "代理主机不能为空。"));
        }

        if (options.Port is < 1 or > 65535)
        {
            return Result<AdbProxySetupResult>.Failure(new ErrorInfo(ErrorKind.Validation, "device.invalid_port", "代理端口必须在 1–65535 之间。"));
        }

        var result = await _adb.EnableProxyAsync(id, options, ct).ConfigureAwait(false);
        return Result<AdbProxySetupResult>.Success(result);
    }

    /// <summary>恢复指定 ADB 设备的代理设置；无已启用记录时返回 NotFound。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> RestoreAdbProxyAsync(string serial, CancellationToken ct = default)
    {
        var id = serial?.Trim() ?? string.Empty;
        if (id.Length == 0)
        {
            return Result.Fail(new ErrorInfo(ErrorKind.Validation, "device.invalid_serial", "ADB 设备序列号不能为空。"));
        }

        if (!await _adb.RestoreProxyAsync(id, ct).ConfigureAwait(false))
        {
            return Result.Fail(new ErrorInfo(ErrorKind.NotFound, "device.adb_setup_not_found", $"设备 {id} 没有可恢复的代理设置，或恢复命令失败。"));
        }

        return Result.Ok();
    }

    /// <summary>统一设备列表（来自设备注册表）。</summary>
    public IReadOnlyList<DeviceEntry> GetDevices() => _registry.All;

    private const string Category = "NetLens.Services.Device.DeviceService";
}

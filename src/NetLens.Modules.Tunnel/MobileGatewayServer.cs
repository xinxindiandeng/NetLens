namespace NetLens.Modules.Tunnel;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 移动网关服务端（M10 的 <c>MobileGatewayServer</c>）：管理隧道网关的启停、已连接设备会话与策略下发快照。
/// 包面复用 <see cref="TunnelGatewayService"/>（上行入管线、下行回写队列）；QUIC/TLS/WebSocket 传输监听尚未接入，
/// 启动只进入运行态并返回入口信息，不伪造真实连接。
/// </summary>
public sealed class MobileGatewayServer : ITunnelServer
{
    private readonly object _sync = new();
    private readonly TunnelGatewayService _gateway;
    private readonly IClock _clock;
    private readonly Dictionary<Guid, ConnectedDevice> _devices = [];
    private TunnelServerOptions _options = new();
    private bool _running;

    /// <summary>构造移动网关。</summary>
    /// <param name="gatewayOptions">底层网关选项（可空，缺省默认地址池）。</param>
    /// <param name="clock">时钟（缺省 <see cref="SystemClock.Instance"/>）。</param>
    public MobileGatewayServer(TunnelGatewayOptions? gatewayOptions = null, IClock? clock = null)
    {
        _gateway = new TunnelGatewayService(gatewayOptions);
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>底层隧道网关（上行包接入与下行回写）。</summary>
    public TunnelGatewayService Gateway => _gateway;

    /// <summary>是否正在运行（已配置网关）。</summary>
    public bool IsRunning
    {
        get
        {
            lock (_sync)
            {
                return _running;
            }
        }
    }

    /// <summary>当前生效的网关选项（未启动时为默认值）。</summary>
    public TunnelServerOptions Options
    {
        get
        {
            lock (_sync)
            {
                return _options;
            }
        }
    }

    /// <summary>当前会话快照（<see cref="ITunnelServer"/> 契约）。</summary>
    public IReadOnlyList<TunnelSession> Sessions => _gateway.Sessions;

    /// <summary>已连接设备快照（含策略下发记录）。</summary>
    public IReadOnlyList<ConnectedDevice> Devices
    {
        get
        {
            lock (_sync)
            {
                return [.. _devices.Values.OrderBy(item => item.ConnectedAt).ThenBy(item => item.ConnectionId)];
            }
        }
    }

    /// <summary>设备连接事件。</summary>
    public event Action<ConnectedDevice>? DeviceConnected;

    /// <summary>设备断开事件（含心跳超时、主动断开与网关停止）。</summary>
    public event Action<ConnectedDevice>? DeviceDisconnected;

    /// <summary>
    /// 启动移动网关：校验端口、设备上限、MTU 与网段后进入运行态；重复调用幂等并返回当前信息。
    /// 不建立真实传输监听。
    /// </summary>
    /// <param name="options">网关选项。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<TunnelServerInfo>> StartAsync(TunnelServerOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        if (options.Port is < 1 or > 65535)
        {
            return Task.FromResult(Result<TunnelServerInfo>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.invalid_options", "隧道监听端口必须在 1–65535 之间。")));
        }

        if (options.MaxDevices <= 0)
        {
            return Task.FromResult(Result<TunnelServerInfo>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.invalid_options", "隧道设备上限必须大于 0。")));
        }

        if (options.DefaultMtu is < 576 or > 9000)
        {
            return Task.FromResult(Result<TunnelServerInfo>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.invalid_options", "隧道 MTU 必须在 576–9000 之间。")));
        }

        if (string.IsNullOrWhiteSpace(options.TunnelNetworkCidr))
        {
            return Task.FromResult(Result<TunnelServerInfo>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.invalid_options", "隧道虚拟网段不能为空。")));
        }

        TunnelServerInfo info;
        lock (_sync)
        {
            if (!_running)
            {
                _options = options;
                _running = true;
            }

            info = BuildInfo();
        }

        return Task.FromResult(Result<TunnelServerInfo>.Success(info));
    }

    /// <inheritdoc />
    async Task ITunnelServer.StartAsync(CancellationToken ct)
    {
        var result = await StartAsync(new TunnelServerOptions(), ct).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            throw new InvalidOperationException(result.Error!.Message);
        }
    }

    /// <summary>停止网关：断开全部设备会话并触发断开事件。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task StopAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        List<ConnectedDevice> removed;
        lock (_sync)
        {
            _running = false;
            removed = [.. _devices.Values];
            _devices.Clear();
        }

        foreach (var device in removed)
        {
            _gateway.Unregister(device.ConnectionId);
            DeviceDisconnected?.Invoke(device);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 登记设备连接：运行中、连接 ID 未重复、设备标识未重复且未超上限时分配虚拟地址并触发 <see cref="DeviceConnected"/>。
    /// </summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="deviceId">设备标识。</param>
    /// <param name="transport">传输类型（缺省 QUIC）。</param>
    public Result<ConnectedDevice> Connect(Guid connectionId, string deviceId, TunnelTransport transport = TunnelTransport.Quic)
    {
        if (connectionId == Guid.Empty)
        {
            return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.invalid_connection", "连接 ID 不能为空。"));
        }

        var id = deviceId?.Trim() ?? string.Empty;
        if (id.Length == 0)
        {
            return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.invalid_device", "设备标识不能为空。"));
        }

        ConnectedDevice device;
        lock (_sync)
        {
            if (!_running)
            {
                return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.not_running", "隧道网关尚未启动。"));
            }

            if (_devices.TryGetValue(connectionId, out var existing))
            {
                return Result<ConnectedDevice>.Success(existing);
            }

            if (_devices.Values.Any(item => item.DeviceId.Equals(id, StringComparison.Ordinal)))
            {
                return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.duplicate_device", $"设备已连接：{id}。"));
            }

            if (_devices.Count >= _options.MaxDevices)
            {
                return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.device_limit", $"隧道设备达到上限 {_options.MaxDevices} 台。"));
            }

            var session = _gateway.Register(connectionId, id, _clock.UtcNow);
            device = new ConnectedDevice(connectionId, id, transport, session.AssignedAddress, session.ConnectedAt);
            _devices[connectionId] = device;
        }

        DeviceConnected?.Invoke(device);
        return Result<ConnectedDevice>.Success(device);
    }

    /// <summary>断开指定连接并触发 <see cref="DeviceDisconnected"/>。</summary>
    /// <param name="connectionId">连接 ID。</param>
    public Result<ConnectedDevice> Disconnect(Guid connectionId)
    {
        ConnectedDevice device;
        lock (_sync)
        {
            if (!_devices.Remove(connectionId, out device!))
            {
                return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.NotFound, "tunnel.device_not_found", $"连接不存在：{connectionId}。"));
            }
        }

        _gateway.Unregister(connectionId);
        DeviceDisconnected?.Invoke(device);
        return Result<ConnectedDevice>.Success(device);
    }

    /// <summary>向指定设备下发策略更新（记录最新策略快照；传输真实下发待接入）。</summary>
    /// <param name="deviceId">设备标识。</param>
    /// <param name="policy">策略更新。</param>
    public Result<ConnectedDevice> SendPolicy(string deviceId, TunnelPolicyUpdate policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        var id = deviceId?.Trim() ?? string.Empty;
        if (id.Length == 0)
        {
            return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.invalid_device", "设备标识不能为空。"));
        }

        ConnectedDevice updated;
        lock (_sync)
        {
            if (!_running)
            {
                return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.Validation, "tunnel.not_running", "隧道网关尚未启动。"));
            }

            var index = _devices.Values.FirstOrDefault(item => item.DeviceId.Equals(id, StringComparison.Ordinal));
            if (index is null)
            {
                return Result<ConnectedDevice>.Failure(new ErrorInfo(ErrorKind.NotFound, "tunnel.device_not_found", $"设备不存在：{id}。"));
            }

            updated = index with { Policy = policy };
            _devices[index.ConnectionId] = updated;
        }

        return Result<ConnectedDevice>.Success(updated);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await _gateway.DisposeAsync().ConfigureAwait(false);
    }

    private TunnelServerInfo BuildInfo() =>
        new(_running, _options.Port, _options.Transport, _options.MaxDevices, _options.TunnelNetworkCidr,
            Note: "仅网关会话与策略状态；QUIC/TLS/WebSocket 传输监听尚未接入。");
}

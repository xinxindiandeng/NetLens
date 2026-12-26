namespace NetLens.Services.Tunnel;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Tunnel;

/// <summary>
/// 隧道服务门面（M10 / §5）：启停移动网关、查询已连接设备、下发策略与转发包面（上行入管线 / 下行回写）。
/// 只做状态编排与日志落点；会话与地址分配由 <see cref="MobileGatewayServer"/> 承担。
/// </summary>
public sealed class TunnelService
{
    private readonly MobileGatewayServer _server;
    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造隧道服务门面。</summary>
    /// <param name="server">移动网关服务端。</param>
    /// <param name="log">日志接收器（可空，缺省空日志）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    public TunnelService(MobileGatewayServer server, ILogSink? log = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        _server = server;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _server.DeviceConnected += OnDeviceConnected;
        _server.DeviceDisconnected += OnDeviceDisconnected;
    }

    /// <summary>隧道网关是否运行中。</summary>
    public bool IsRunning => _server.IsRunning;

    /// <summary>底层隧道网关（上行回调 / 下行队列）。</summary>
    public TunnelGatewayService Gateway => _server.Gateway;

    /// <summary>设备连接事件（转发自网关服务端）。</summary>
    public event Action<ConnectedDevice>? DeviceConnected;

    /// <summary>设备断开事件（转发自网关服务端）。</summary>
    public event Action<ConnectedDevice>? DeviceDisconnected;

    /// <summary>启动隧道网关；选项非法时返回校验失败，重复启动幂等。</summary>
    /// <param name="options">网关选项。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<TunnelServerInfo>> StartGatewayAsync(TunnelServerOptions options, CancellationToken ct = default) =>
        _server.StartAsync(options, ct);

    /// <summary>停止隧道网关（断开全部设备并触发断开事件；未运行时返回成功）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> StopGatewayAsync(CancellationToken ct = default)
    {
        await _server.StopAsync(ct).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>当前已连接设备快照（含策略下发记录）。</summary>
    public IReadOnlyList<ConnectedDevice> GetConnectedDevices() => _server.Devices;

    /// <summary>登记设备连接（运行中且未超上限 / 未重复时分配虚拟地址）。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="deviceId">设备标识。</param>
    /// <param name="transport">传输类型（缺省 QUIC）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ConnectedDevice>> ConnectDeviceAsync(Guid connectionId, string deviceId, TunnelTransport transport = TunnelTransport.Quic, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_server.Connect(connectionId, deviceId, transport));
    }

    /// <summary>断开指定连接；<paramref name="heartbeatTimeout"/> 为 true 时按心跳超时记 <c>TUN-2001</c>。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="heartbeatTimeout">是否由心跳超时触发。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ConnectedDevice>> DisconnectDeviceAsync(Guid connectionId, bool heartbeatTimeout = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var result = _server.Disconnect(connectionId);
        if (result.IsSuccess && heartbeatTimeout)
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.TunnelHeartbeatMissed, $"隧道设备心跳超时：{result.Value!.DeviceId}（{result.Value.ConnectionId}）。"));
        }

        return Task.FromResult(result);
    }

    /// <summary>向指定设备下发策略更新（记录最新策略快照）。</summary>
    /// <param name="deviceId">设备标识。</param>
    /// <param name="policy">策略更新。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ConnectedDevice>> SendPolicyAsync(string deviceId, TunnelPolicyUpdate policy, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(_server.SendPolicy(deviceId, policy));
    }

    /// <summary>设备上行的 IP 包进入管线回调；未登记连接或无订阅者返回 <c>false</c>。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="ipPacket">IP 包。</param>
    /// <param name="ct">取消令牌。</param>
    public ValueTask<bool> IngestIpPacketAsync(Guid connectionId, ReadOnlyMemory<byte> ipPacket, CancellationToken ct = default) =>
        _server.Gateway.OnIpPacketAsync(connectionId, ipPacket, ct);

    /// <summary>向连接回写下行 IP 包；连接不存在或队列已满返回 <c>false</c>。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="ipPacket">IP 包。</param>
    public bool SendDownlinkPacket(Guid connectionId, ReadOnlyMemory<byte> ipPacket) =>
        _server.Gateway.PushBackPacket(connectionId, ipPacket);

    /// <summary>读取某连接的下行 IP 包流；连接注销后结束。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public IAsyncEnumerable<ReadOnlyMemory<byte>> ReadDownlinkPacketsAsync(Guid connectionId, CancellationToken ct = default) =>
        _server.Gateway.ReadBackPacketsAsync(connectionId, ct);

    private void OnDeviceConnected(ConnectedDevice device)
    {
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.TunnelDeviceConnected, $"隧道设备连接：{device.DeviceId} @ {device.AssignedAddress}（{device.Transport}）。", DeviceId: device.DeviceId));
        DeviceConnected?.Invoke(device);
    }

    private void OnDeviceDisconnected(ConnectedDevice device)
    {
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.TunnelDeviceConnected, $"隧道设备断开：{device.DeviceId}（{device.ConnectionId}）。", DeviceId: device.DeviceId));
        DeviceDisconnected?.Invoke(device);
    }

    private const string Category = "NetLens.Services.Tunnel.TunnelService";
}

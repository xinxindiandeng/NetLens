namespace NetLens.Services.Remote;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Remote;

/// <summary>
/// 远程服务门面（M12 / §5）：启停远程 Agent 服务端、登记 / 断开 Agent 连接、按请求创建远程抓包源（Agent / SSH tshark / rpcap）。
/// 远程传输尚未接入，创建源与登记连接真实可用，打开源或读取包流返回结构化 Unsupported。
/// </summary>
public sealed class RemoteService
{
    private readonly IRemoteSourceFactory _factory;
    private readonly AgentServer _server;
    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造远程服务门面。</summary>
    /// <param name="factory">远程源工厂。</param>
    /// <param name="server">Agent 服务端（可空，缺省新建）。</param>
    /// <param name="log">日志接收器（可空，缺省空日志）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    public RemoteService(IRemoteSourceFactory factory, AgentServer? server = null, ILogSink? log = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(factory);
        _factory = factory;
        _server = server ?? new AgentServer(clock);
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _server.AgentConnected += OnAgentConnected;
        _server.AgentDisconnected += OnAgentDisconnected;
    }

    /// <summary>Agent 服务端是否运行中。</summary>
    public bool IsRunning => _server.IsRunning;

    /// <summary>底层 Agent 服务端（包流读取等）。</summary>
    public AgentServer Server => _server;

    /// <summary>启动 Agent 服务端；选项非法时返回校验失败，重复启动幂等。</summary>
    /// <param name="options">服务端选项。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<AgentServerInfo>> StartAgentServerAsync(AgentServerOptions options, CancellationToken ct = default) =>
        _server.StartAsync(options, ct);

    /// <summary>停止 Agent 服务端（断开全部已登记 Agent；未运行时返回成功）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result> StopAgentServerAsync(CancellationToken ct = default)
    {
        await _server.StopAsync(ct).ConfigureAwait(false);
        return Result.Ok();
    }

    /// <summary>当前已连接的 Agent 列表。</summary>
    public IReadOnlyList<ConnectedAgent> GetAgents() => _server.Agents;

    /// <summary>
    /// 按类型创建远程抓包源：主机为空、端口越界或类型未知时返回校验失败；
    /// 成功返回源对象（其 <c>OpenAsync</c> 当前抛结构化 Unsupported）。
    /// </summary>
    /// <param name="request">远程源请求。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ICaptureSource>> CreateRemoteSourceAsync(RemoteSourceRequest request, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        ct.ThrowIfCancellationRequested();
        var host = request.Host?.Trim() ?? string.Empty;
        if (host.Length == 0)
        {
            return Task.FromResult(Result<ICaptureSource>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_request", "远程主机不能为空。")));
        }

        var defaultPort = request.Kind switch
        {
            RemoteSourceKind.Agent => 8443,
            RemoteSourceKind.SshTShark => 22,
            RemoteSourceKind.Rpcap => 2002,
            _ => 0,
        };
        if (defaultPort == 0)
        {
            return Task.FromResult(Result<ICaptureSource>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_request", $"未知的远程源类型：{request.Kind}。")));
        }

        var port = request.Port ?? defaultPort;
        if (port is < 1 or > 65535)
        {
            return Task.FromResult(Result<ICaptureSource>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_port", "远程端口必须在 1–65535 之间。")));
        }

        ICaptureSource source;
        try
        {
            source = request.Kind switch
            {
                RemoteSourceKind.Agent => _factory.CreateAgent(new RemoteAgentOptions(
                    Host: host,
                    Port: port,
                    Token: request.Token ?? string.Empty,
                    Transport: request.Transport,
                    ServerCertFingerprint: request.ServerCertFingerprint,
                    BpfFilter: request.BpfFilter)),
                RemoteSourceKind.SshTShark => _factory.CreateSsh(new SshTSharkOptions(
                    Host: host,
                    Port: port,
                    User: request.User ?? string.Empty,
                    RemoteInterface: request.RemoteInterface ?? "any",
                    BpfFilter: request.BpfFilter)),
                // rpcap 没有独立的密码字段，统一请求里用 Token 承载密码（与 Agent 令牌复用同一入参）。
                _ => _factory.CreateRpcap(new RpcapOptions(Host: host, Port: port, User: request.User, InterfaceName: request.RemoteInterface, Password: request.Token)),
            };
        }
        catch (ArgumentException ex)
        {
            return Task.FromResult(Result<ICaptureSource>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_request", ex.Message)));
        }

        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.RemoteAgentActivity, $"远程源已创建：{request.Kind} {host}:{port}。"));
        return Task.FromResult(Result<ICaptureSource>.Success(source));
    }

    /// <summary>登记 Agent 连接（令牌缺失 / 不匹配记 <c>RMT-2002</c>）。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="hello">Agent 握手信息。</param>
    /// <param name="token">连接令牌。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ConnectedAgent>> AcceptAgentAsync(Guid connectionId, AgentHello hello, string? token = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(hello);
        var result = _server.Register(connectionId, hello, token);
        if (!result.IsSuccess && result.Error!.Code == "remote.auth_failed")
        {
            _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, LogEvents.RemoteAuthFailed, $"远程 Agent 认证失败：{hello.AgentId}。"));
        }

        return Task.FromResult(result);
    }

    /// <summary>断开指定 Agent 连接。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="agent">被移除的连接（不存在时为 <c>null</c>）。</param>
    public bool DisconnectAgent(Guid connectionId, out ConnectedAgent? agent) => _server.Unregister(connectionId, out agent);

    private void OnAgentConnected(ConnectedAgent agent)
    {
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.RemoteAgentActivity, $"远程 Agent 已连接：{agent.AgentId}（{agent.Version} / {agent.Platform}）。"));
    }

    private void OnAgentDisconnected(ConnectedAgent agent)
    {
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.RemoteAgentDisconnected, $"远程 Agent 已断开：{agent.AgentId}。"));
    }

    private const string Category = "NetLens.Services.Remote.RemoteService";
}

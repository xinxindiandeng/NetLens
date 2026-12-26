namespace NetLens.Modules.Remote;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 远程 Agent 服务端（M12）：维护 Agent 连接登记、令牌校验与上限控制。
/// QUIC/TLS/WebSocket 监听与数据通道尚未接入，启动只进入运行态；读取包流会返回结构化 Unsupported。
/// </summary>
public sealed class AgentServer
{
    private readonly object _sync = new();
    private readonly IClock _clock;
    private readonly Dictionary<Guid, ConnectedAgent> _agents = [];
    private AgentServerOptions _options = new();
    private bool _running;

    /// <summary>构造 Agent 服务端。</summary>
    /// <param name="clock">时钟（缺省 <see cref="SystemClock.Instance"/>）。</param>
    public AgentServer(IClock? clock = null) => _clock = clock ?? SystemClock.Instance;

    /// <summary>是否处于运行态。</summary>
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

    /// <summary>当前生效的选项（未启动时为默认值）。</summary>
    public AgentServerOptions Options
    {
        get
        {
            lock (_sync)
            {
                return _options;
            }
        }
    }

    /// <summary>已连接的 Agent 快照。</summary>
    public IReadOnlyList<ConnectedAgent> Agents
    {
        get
        {
            lock (_sync)
            {
                return [.. _agents.Values.OrderBy(item => item.ConnectedAt).ThenBy(item => item.ConnectionId)];
            }
        }
    }

    /// <summary>Agent 连接事件。</summary>
    public event Action<ConnectedAgent>? AgentConnected;

    /// <summary>Agent 断开事件。</summary>
    public event Action<ConnectedAgent>? AgentDisconnected;

    /// <summary>启动 Agent 服务端（校验端口与连接上限；重复调用幂等）。不建立真实传输监听。</summary>
    /// <param name="options">服务端选项。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<AgentServerInfo>> StartAsync(AgentServerOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        if (options.Port is < 1 or > 65535)
        {
            return Task.FromResult(Result<AgentServerInfo>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_options", "Agent 服务端端口必须在 1–65535 之间。")));
        }

        if (options.MaxAgents <= 0)
        {
            return Task.FromResult(Result<AgentServerInfo>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_options", "Agent 连接上限必须大于 0。")));
        }

        AgentServerInfo info;
        lock (_sync)
        {
            if (!_running)
            {
                _options = options;
                _running = true;
            }

            info = new AgentServerInfo(true, _options.Port, _options.Transport, _options.MaxAgents,
                Note: "Agent 传输监听尚未接入；仅维护连接登记、令牌校验与上限。");
        }

        return Task.FromResult(Result<AgentServerInfo>.Success(info));
    }

    /// <summary>停止服务端并断开全部已登记 Agent。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task StopAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        List<ConnectedAgent> removed;
        lock (_sync)
        {
            _running = false;
            removed = [.. _agents.Values];
            _agents.Clear();
        }

        foreach (var agent in removed)
        {
            AgentDisconnected?.Invoke(agent);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// 登记 Agent 连接：校验运行态、令牌（<see cref="AgentServerOptions.RequireToken"/>）、上限与重复标识。
    /// </summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="hello">Agent 握手信息。</param>
    /// <param name="token">连接携带的令牌。</param>
    public Result<ConnectedAgent> Register(Guid connectionId, AgentHello hello, string? token = null)
    {
        ArgumentNullException.ThrowIfNull(hello);
        if (connectionId == Guid.Empty)
        {
            return Result<ConnectedAgent>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_connection", "连接 ID 不能为空。"));
        }

        var agentId = hello.AgentId?.Trim() ?? string.Empty;
        if (agentId.Length == 0)
        {
            return Result<ConnectedAgent>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.invalid_agent", "Agent 标识不能为空。"));
        }

        ConnectedAgent connected;
        lock (_sync)
        {
            if (!_running)
            {
                return Result<ConnectedAgent>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.not_running", "Agent 服务端尚未启动。"));
            }

            if (_options.RequireToken && (string.IsNullOrEmpty(token) || !string.Equals(token, _options.Token, StringComparison.Ordinal)))
            {
                return Result<ConnectedAgent>.Failure(new ErrorInfo(ErrorKind.Permission, "remote.auth_failed", "Agent 令牌缺失或不匹配，已拒绝连接。"));
            }

            if (_agents.TryGetValue(connectionId, out var existing))
            {
                return Result<ConnectedAgent>.Success(existing);
            }

            if (_agents.Values.Any(item => item.AgentId.Equals(agentId, StringComparison.Ordinal)))
            {
                return Result<ConnectedAgent>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.duplicate_agent", $"Agent 已连接：{agentId}。"));
            }

            if (_agents.Count >= _options.MaxAgents)
            {
                return Result<ConnectedAgent>.Failure(new ErrorInfo(ErrorKind.Validation, "remote.agent_limit", $"Agent 连接达到上限 {_options.MaxAgents} 个。"));
            }

            connected = new ConnectedAgent(connectionId, agentId, string.IsNullOrWhiteSpace(hello.Version) ? "unknown" : hello.Version.Trim(), string.IsNullOrWhiteSpace(hello.Platform) ? "unknown" : hello.Platform.Trim(), _clock.UtcNow);
            _agents[connectionId] = connected;
        }

        AgentConnected?.Invoke(connected);
        return Result<ConnectedAgent>.Success(connected);
    }

    /// <summary>注销 Agent 连接并触发断开事件。</summary>
    /// <param name="connectionId">连接 ID。</param>
    /// <param name="agent">被移除的连接（不存在时为 <c>null</c>）。</param>
    public bool Unregister(Guid connectionId, out ConnectedAgent? agent)
    {
        lock (_sync)
        {
            if (!_agents.Remove(connectionId, out agent))
            {
                agent = null;
                return false;
            }
        }

        AgentDisconnected?.Invoke(agent);
        return true;
    }

    /// <summary>读取指定 Agent 的包流（真实传输未接入时抛出结构化 <see cref="ErrorKind.Unsupported"/>）。</summary>
    /// <param name="agentId">Agent 标识。</param>
    /// <param name="ct">取消令牌。</param>
    public IAsyncEnumerable<RawPacket> ReadPacketsAsync(string agentId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        throw new NetLensException(new ErrorInfo(
            ErrorKind.Unsupported,
            "remote.agent_server.unavailable",
            $"Agent {agentId} 的远端包流尚未接入（运行中={_running}，已登记 {_agents.Count} 个）。",
            Hint: "Agent 传输（QUIC/TLS/WebSocket）尚未实现，本批次仅提供连接登记与上限控制。"));
    }
}

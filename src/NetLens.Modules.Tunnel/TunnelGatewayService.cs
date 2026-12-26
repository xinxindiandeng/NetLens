namespace NetLens.Modules.Tunnel;

using System.Net;
using System.Threading.Channels;
using NetLens.Kernel.Models;

/// <summary>
/// 内存隧道网关（M10）：按连接分配虚拟地址、把设备上送的 IP 包交给回调（进入管线），
/// 并可向指定连接回写下行 IP 包；不建立真实 TUN / QUIC 传输（由传输层后续接入）。
/// </summary>
public sealed class TunnelGatewayService : IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly TunnelGatewayOptions _options;
    private readonly Dictionary<Guid, SessionState> _sessions = [];
    private readonly IPAddress _poolStart;
    private int _nextHost;

    /// <summary>构造隧道网关。</summary>
    public TunnelGatewayService(TunnelGatewayOptions? options = null)
    {
        _options = options ?? new TunnelGatewayOptions();
        _poolStart = IPAddress.TryParse(_options.PoolStart, out var parsed) ? parsed : IPAddress.Parse("10.66.0.2");
    }

    /// <summary>上行包回调（连接 ID、IP 包）；返回 <c>true</c> 表示已接收。</summary>
    public event Action<Guid, ReadOnlyMemory<byte>>? PacketIngested;

    /// <summary>当前会话数。</summary>
    public int SessionCount
    {
        get
        {
            lock (_sync)
            {
                return _sessions.Count;
            }
        }
    }

    /// <summary>注册设备连接并分配地址。</summary>
    public TunnelSession Register(Guid connectionId, string deviceId, DateTimeOffset? now = null)
    {
        if (connectionId == Guid.Empty)
        {
            throw new ArgumentException("连接 ID 不能为空。", nameof(connectionId));
        }

        lock (_sync)
        {
            if (_sessions.TryGetValue(connectionId, out var existing))
            {
                return existing.Session;
            }

            var address = AllocateAddress();
            var session = new TunnelSession(connectionId, string.IsNullOrWhiteSpace(deviceId) ? "unknown" : deviceId, TunnelTransport.Quic, address, now ?? DateTimeOffset.UtcNow);
            _sessions[connectionId] = new SessionState(session);
            return session;
        }
    }

    /// <summary>注销连接（关闭其下行队列）。</summary>
    public bool Unregister(Guid connectionId)
    {
        SessionState? session;
        lock (_sync)
        {
            if (!_sessions.Remove(connectionId, out session))
            {
                return false;
            }
        }

        session.Writer.TryComplete();
        return true;
    }

    /// <summary>当前会话快照。</summary>
    public IReadOnlyList<TunnelSession> Sessions
    {
        get
        {
            lock (_sync)
            {
                return [.. _sessions.Values.Select(item => item.Session)];
            }
        }
    }

    /// <summary>接收设备上送的 IP 包；未登记连接或未注册回调返回 <c>false</c>。</summary>
    public ValueTask<bool> OnIpPacketAsync(Guid connectionId, ReadOnlyMemory<byte> ipPacket, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_sync)
        {
            if (!_sessions.ContainsKey(connectionId))
            {
                return ValueTask.FromResult(false);
            }
        }

        var handler = PacketIngested;
        if (handler is null)
        {
            return ValueTask.FromResult(false);
        }

        handler.Invoke(connectionId, ipPacket);
        return ValueTask.FromResult(true);
    }

    /// <summary>向连接回写一个下行 IP 包；连接不存在或队列已满（丢弃最旧）返回 <c>false</c>。</summary>
    public bool PushBackPacket(Guid connectionId, ReadOnlyMemory<byte> ipPacket)
    {
        SessionState? session;
        lock (_sync)
        {
            if (!_sessions.TryGetValue(connectionId, out session))
            {
                return false;
            }
        }

        return session.Writer.TryWrite(ipPacket);
    }

    /// <summary>读取某连接的下行 IP 包流；连接注销后结束。</summary>
    public IAsyncEnumerable<ReadOnlyMemory<byte>> ReadBackPacketsAsync(Guid connectionId, CancellationToken ct = default)
    {
        SessionState? session;
        lock (_sync)
        {
            _sessions.TryGetValue(connectionId, out session);
        }

        return session is null ? EmptyAsync(ct) : ReadAsync(session, ct);
    }

    /// <summary>分配地址（超出 /24 仅回绕最后一段并保留同网段）。</summary>
    private string AllocateAddress()
    {
        var baseBytes = _poolStart.GetAddressBytes();
        if (baseBytes.Length != 4)
        {
            return _poolStart.ToString();
        }

        var host = (_nextHost++ % 250) + 1;
        return $"{baseBytes[0]}.{baseBytes[1]}.{baseBytes[2]}.{(baseBytes[3] + host - 1) % 254 + 1}";
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> ReadAsync(SessionState session, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        try
        {
            await foreach (var packet in session.Reader.ReadAllAsync(ct).ConfigureAwait(false))
            {
                yield return packet;
            }
        }
        finally
        {
            // 迭代结束或取消时不做额外清理（会话由 Unregister 维护）。
        }
    }

    private static async IAsyncEnumerable<ReadOnlyMemory<byte>> EmptyAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        yield break;
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        lock (_sync)
        {
            foreach (var item in _sessions.Values)
            {
                item.Writer.TryComplete();
            }

            _sessions.Clear();
        }

        return ValueTask.CompletedTask;
    }

    private sealed class SessionState
    {
        public SessionState(TunnelSession session)
        {
            Session = session;
            var channel = Channel.CreateBounded<ReadOnlyMemory<byte>>(new BoundedChannelOptions(Math.Max(16, 256))
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = false,
                SingleWriter = false,
            });
            Writer = channel.Writer;
            Reader = channel.Reader;
        }

        public TunnelSession Session { get; }

        public ChannelWriter<ReadOnlyMemory<byte>> Writer { get; }

        public ChannelReader<ReadOnlyMemory<byte>> Reader { get; }
    }
}

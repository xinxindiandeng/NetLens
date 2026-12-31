namespace NetLens.Modules.Remote;

using System.Diagnostics;
using System.Net.Sockets;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>远程源工厂（M12）：按模式创建远程 Agent / SSH tshark / rpcap 抓包源。</summary>
public sealed class RemoteSourceFactory : IRemoteSourceFactory
{
    /// <inheritdoc />
    public ICaptureSource CreateAgent(RemoteAgentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Host);
        return new RemoteAgentCaptureSource(options);
    }

    /// <inheritdoc />
    public ICaptureSource CreateSsh(SshTSharkOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Host);
        return new SshTSharkCaptureSource(options);
    }

    /// <inheritdoc />
    public ICaptureSource CreateRpcap(RpcapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Host);
        return new RpcapCaptureSource(options);
    }
}

/// <summary>远程抓包源公共骨架：声明类型与能力，打开时返回结构化 Unsupported（Agent / SSH 传输尚未接入）。</summary>
/// <param name="kind">源类型。</param>
/// <param name="codeUnavailable">未接入错误码。</param>
/// <param name="description">中文说明（含目标端点）。</param>
public abstract class RemoteCaptureSourceBase(CaptureSourceKind kind, string codeUnavailable, string description) : ICaptureSource
{
    /// <inheritdoc />
    public CaptureSourceKind Kind { get; } = kind;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities { get; } = new(SupportsKernelFilter: true);

    /// <summary>未接入错误码。</summary>
    public string UnavailableCode { get; } = codeUnavailable;

    /// <inheritdoc />
    public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        throw new NetLensException(new ErrorInfo(
            ErrorKind.Unsupported,
            UnavailableCode,
            description,
            Hint: "远程传输（QUIC Agent / SSH）尚未接入；rpcap 源已可直接使用。"));
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        await Task.CompletedTask;
        yield break;
    }

    /// <inheritdoc />
    public ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }
}

/// <summary>远程 Agent 抓包源（M12）：声明为 <see cref="CaptureSourceKind.RemoteAgent"/>，传输未接入。</summary>
public sealed class RemoteAgentCaptureSource : RemoteCaptureSourceBase
{
    /// <summary>由远程 Agent 选项构造。</summary>
    public RemoteAgentCaptureSource(RemoteAgentOptions options)
        : base(
            CaptureSourceKind.RemoteAgent,
            "remote.agent.unavailable",
            $"远程 Agent 传输尚未接入（目标 {options.Host}:{options.Port}，{options.Transport}）。")
    {
        Options = options;
    }

    /// <summary>源选项。</summary>
    public RemoteAgentOptions Options { get; }
}

/// <summary>SSH tshark 抓包源（M12）：声明为 <see cref="CaptureSourceKind.SshTShark"/>，SSH 传输未接入。</summary>
public sealed class SshTSharkCaptureSource : RemoteCaptureSourceBase
{
    /// <summary>由 SSH 选项构造。</summary>
    public SshTSharkCaptureSource(SshTSharkOptions options)
        : base(
            CaptureSourceKind.SshTShark,
            "remote.ssh.unavailable",
            $"SSH tshark 传输尚未接入（目标 {options.Host}:{options.Port}，接口 {options.RemoteInterface}）。")
    {
        Options = options;
    }

    /// <summary>源选项。</summary>
    public SshTSharkOptions Options { get; }
}

/// <summary>
/// rpcap 抓包源（M12）：走 <see cref="RpcapClient"/> 的明文 rpcap 协议（认证 → 枚举/打开接口 → 开始抓包 → 读 PACKET 帧）。
/// </summary>
/// <remarks>
/// 接口取自 <see cref="RpcapOptions.InterfaceName"/>，为空时使用 FINDALLIF 的第一个接口。
/// <c>ponytail:</c> 服务端过滤需要已编译的 BPF 指令表，本批次不下发 <see cref="CaptureOpenOptions.BpfFilter"/>（不假装已过滤）；
/// 升级路径是接 <c>pcap_compile</c> 后按 rpcap_filter 下发 UPDATEFILTER_REQ。
/// </remarks>
public sealed class RpcapCaptureSource : ICaptureSource
{
    private readonly RpcapOptions _options;
    private readonly Stopwatch _elapsed = new();
    private RpcapClient? _client;
    private TimeSpan _duration;
    private long _maxPackets;
    private long _packets;
    private long _bytes;
    private long _dropped;
    private long _interfaceDropped;

    /// <summary>由 rpcap 选项构造。</summary>
    /// <param name="options">rpcap 选项。</param>
    public RpcapCaptureSource(RpcapOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(options.Host);
        _options = options;
    }

    /// <summary>源选项。</summary>
    public RpcapOptions Options => _options;

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.Rpcap;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities => new(SupportsPromiscuous: true);

    /// <inheritdoc />
    public async ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        var client = await RpcapClient.ConnectAsync(_options, ct).ConfigureAwait(false);
        try
        {
            var name = _options.InterfaceName;
            if (string.IsNullOrWhiteSpace(name))
            {
                var interfaces = await client.FindAllInterfacesAsync(ct).ConfigureAwait(false);
                if (interfaces.Count == 0)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "remote.rpcap.no_interface", "rpcapd 未报告任何可抓包接口。"));
                }

                name = interfaces[0].Name;
            }

            await client.OpenAsync(name, ct).ConfigureAwait(false);
            await client.StartCaptureAsync(
                options.SnapLen,
                options.ReadTimeout ?? TimeSpan.FromMilliseconds(100),
                options.Promiscuous,
                ct).ConfigureAwait(false);
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        _client = client;
        _duration = options.Duration is { } duration && duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
        _maxPackets = options.MaxPackets is { } max && max > 0 ? max : 0;
        _packets = 0;
        _bytes = 0;
        _dropped = 0;
        _interfaceDropped = 0;
        _elapsed.Restart();
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var client = _client ?? throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "remote.rpcap.not_open", "rpcap 源尚未打开。"));
        await foreach (var packet in client.ReadPacketsAsync(ct).ConfigureAwait(false))
        {
            if (ct.IsCancellationRequested || (_maxPackets > 0 && _packets >= _maxPackets))
            {
                yield break;
            }

            if (_duration > TimeSpan.Zero && _elapsed.Elapsed >= _duration)
            {
                yield break;
            }

            _packets++;
            _bytes += packet.Data.Length;
            yield return packet;
        }
    }

    /// <inheritdoc />
    public async ValueTask CloseAsync(CancellationToken ct)
    {
        var client = Interlocked.Exchange(ref _client, null);
        if (client is null)
        {
            return;
        }

        try
        {
            var stats = await client.GetStatisticsAsync(ct).ConfigureAwait(false);
            _interfaceDropped = stats.InterfaceDropped;
            _dropped = stats.InterfaceDropped + stats.KernelDropped;
        }
        catch (Exception ex) when (ex is NetLensException or IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // 统计只用于展示：取不到不阻塞关闭。
        }

        await client.DisposeAsync().ConfigureAwait(false);
        _elapsed.Stop();
    }

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics() => new(_packets, _dropped, _bytes, _interfaceDropped);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }
}

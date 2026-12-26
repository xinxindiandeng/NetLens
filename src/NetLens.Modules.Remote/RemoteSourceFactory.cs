namespace NetLens.Modules.Remote;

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

/// <summary>远程抓包源公共骨架：声明类型与能力，打开时返回结构化 Unsupported（传输尚未接入）。</summary>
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
            Hint: "远程传输（QUIC Agent / SSH / rpcap）尚未接入，本批次仅提供源声明与工厂。"));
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

/// <summary>rpcap 抓包源（M12）：声明为 <see cref="CaptureSourceKind.Rpcap"/>，rpcap 传输未接入。</summary>
public sealed class RpcapCaptureSource : RemoteCaptureSourceBase
{
    /// <summary>由 rpcap 选项构造。</summary>
    public RpcapCaptureSource(RpcapOptions options)
        : base(
            CaptureSourceKind.Rpcap,
            "remote.rpcap.unavailable",
            $"rpcap 传输尚未接入（目标 {options.Host}:{options.Port}）。")
    {
        Options = options;
    }

    /// <summary>源选项。</summary>
    public RpcapOptions Options { get; }
}

namespace NetLens.Services.Session;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 回放抓包源（HAR 导入等离线重建场景）：把已构造好的原始包序列按顺序喂给捕获服务的统一处理管线。
/// 不接触文件与外部工具，序号/解析/流/事务/存储全部复用现有链路。
/// </summary>
internal sealed class ReplayPacketSource : ICaptureSource
{
    private readonly IReadOnlyList<RawPacket> _packets;
    private bool _opened;
    private long _packetsRead;
    private long _bytesRead;

    /// <summary>构造回放源。</summary>
    public ReplayPacketSource(IReadOnlyList<RawPacket> packets)
    {
        ArgumentNullException.ThrowIfNull(packets);
        _packets = packets;
    }

    /// <inheritdoc />
    public CaptureSourceKind Kind => CaptureSourceKind.File;

    /// <inheritdoc />
    public CaptureCapabilities Capabilities => CaptureCapabilities.OfflineFile;

    /// <inheritdoc />
    public ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        ct.ThrowIfCancellationRequested();
        _opened = true;
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<RawPacket> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (!_opened)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "capture.replay.not_open", "回放抓包源尚未打开。"));
        }

        foreach (var packet in _packets)
        {
            ct.ThrowIfCancellationRequested();
            _packetsRead++;
            _bytesRead += packet.Data.Length;
            yield return packet;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public CaptureStatisticsSnapshot GetStatistics() => new(_packetsRead, 0, _bytesRead, 0);

    /// <inheritdoc />
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}

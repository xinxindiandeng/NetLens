namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>抓包源契约（所有源实现同一契约，UI/服务不得感知驱动细节）。</summary>
public interface ICaptureSource : IAsyncDisposable
{
    /// <summary>源类型。</summary>
    CaptureSourceKind Kind { get; }

    /// <summary>能力声明。</summary>
    CaptureCapabilities Capabilities { get; }

    /// <summary>打开源。</summary>
    ValueTask OpenAsync(CaptureOpenOptions options, CancellationToken ct);

    /// <summary>按到达顺序异步读取原始包（保序，不重排）。</summary>
    IAsyncEnumerable<RawPacket> ReadAsync(CancellationToken ct);

    /// <summary>暂停读取（不支持实时暂停的源为空操作）。</summary>
    ValueTask PauseAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <summary>恢复读取。</summary>
    ValueTask ResumeAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <summary>更新内核过滤器（不支持的源为空操作）。</summary>
    ValueTask SetKernelFilterAsync(string? bpf, CancellationToken ct) => ValueTask.CompletedTask;

    /// <summary>关闭源并释放句柄。</summary>
    ValueTask CloseAsync(CancellationToken ct) => ValueTask.CompletedTask;

    /// <summary>读取统计快照。</summary>
    CaptureStatisticsSnapshot GetStatistics() => new();
}

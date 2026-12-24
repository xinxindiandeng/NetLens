namespace NetLens.Kernel.Models;

/// <summary>同连接后续包 TCP 序号补偿结果状态（主文档 §13.4.3）。</summary>
public enum SequenceCompensationStatus
{
    /// <summary>非 TCP 帧或缺少流键，不适用补偿。</summary>
    NotApplicable,

    /// <summary>补偿表无该流偏移，帧保持不变。</summary>
    Unchanged,

    /// <summary>已补偿 seq/ack 并重算 TCP 校验和。</summary>
    Compensated,

    /// <summary>无法定位区间（跨越缺口），按 fail-closed 保持原帧。</summary>
    Failed,
}

/// <summary>同连接后续包 TCP 序号补偿结果。</summary>
/// <param name="Status">结果状态。</param>
/// <param name="Frame">补偿后的帧（未补偿/失败时为原帧）。</param>
/// <param name="Patch">补偿表给出的 (seq, ack?) 结果（不适用/失败时为 <c>null</c>）。</param>
/// <param name="Reason">失败/不适用说明（可空）。</param>
public sealed record SequenceCompensationResult(
    SequenceCompensationStatus Status,
    ReadOnlyMemory<byte> Frame,
    SequencePatch? Patch = null,
    string? Reason = null)
{
    /// <summary>是否已实际补偿。</summary>
    public bool IsCompensated => Status == SequenceCompensationStatus.Compensated;

    /// <summary>是否因无法定位区间而 fail-closed。</summary>
    public bool IsFailed => Status == SequenceCompensationStatus.Failed;
}

namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>
/// 协议修复上下文（主文档 §13.4.2）：一次修复链运行中传给每个 <see cref="Contracts.IProtocolRepairer"/> 的只读输入与可写帧。
/// </summary>
/// <remarks>
/// <see cref="OriginalFrame"/> 是改包前的源帧（只读），<see cref="MutableFrame"/> 是已应用算子（以及前序修复器）后的当前帧，
/// 修复器不得修改 <see cref="OriginalFrame"/>；需要改字节时在副本上写并返回新的 <see cref="RepairResult.Frame"/>。
/// </remarks>
public readonly ref struct RepairContext
{
    /// <summary>构造修复上下文。</summary>
    /// <param name="originalFrame">改包前的源帧（只读）。</param>
    /// <param name="mutableFrame">当前待修复帧（可写）。</param>
    /// <param name="changedRanges">已变化区间（帧内偏移；可空）。</param>
    /// <param name="options">修复开关。</param>
    /// <param name="topProtocol">推断的顶层协议（无法识别时为 <see cref="ProtocolId.Unknown"/>）。</param>
    /// <param name="flowKey">流键（可空）。</param>
    /// <param name="direction">包方向（默认 <see cref="PacketDirection.Unknown"/>）。</param>
    /// <param name="at">修复时刻（用于序号补偿表 TTL；默认 <see langword="default"/>）。</param>
    public RepairContext(
        ReadOnlySpan<byte> originalFrame,
        Span<byte> mutableFrame,
        IReadOnlyList<ByteRange>? changedRanges,
        RepairOptions options,
        ProtocolId topProtocol,
        FlowKey? flowKey = null,
        PacketDirection direction = PacketDirection.Unknown,
        DateTimeOffset at = default)
    {
        OriginalFrame = originalFrame;
        MutableFrame = mutableFrame;
        ChangedRanges = changedRanges ?? [];
        Options = options ?? new RepairOptions();
        TopProtocol = topProtocol;
        FlowKey = flowKey;
        Direction = direction;
        At = at;
    }

    /// <summary>改包前的源帧（只读）。</summary>
    public ReadOnlySpan<byte> OriginalFrame { get; }

    /// <summary>当前待修复帧（可写）。</summary>
    public Span<byte> MutableFrame { get; }

    /// <summary>已变化区间（帧内偏移）。</summary>
    public IReadOnlyList<ByteRange> ChangedRanges { get; }

    /// <summary>修复开关。</summary>
    public RepairOptions Options { get; }

    /// <summary>推断的顶层协议。</summary>
    public ProtocolId TopProtocol { get; }

    /// <summary>流键（可空）。</summary>
    public FlowKey? FlowKey { get; }

    /// <summary>包方向。</summary>
    public PacketDirection Direction { get; }

    /// <summary>修复时刻。</summary>
    public DateTimeOffset At { get; }

    /// <summary>当前帧相对源帧的长度变化（正=变长，负=变短）。</summary>
    public int LengthDelta => MutableFrame.Length - OriginalFrame.Length;

    /// <summary>长度是否发生变化。</summary>
    public bool IsLengthChanged => MutableFrame.Length != OriginalFrame.Length;

    /// <summary>当前帧字节是否与源帧不同（含长度变化）。</summary>
    public bool IsChanged => !MutableFrame.SequenceEqual(OriginalFrame);
}

/// <summary>单个修复器的输出（主文档 §13.4.2）。</summary>
/// <param name="Frame">修复后的帧字节；为空数组表示未改动（沿用当前帧）。</param>
/// <param name="Issues">修复产生的问题（Error/Blocker 会终止修复链）。</param>
/// <param name="Applied">本次实际生效的修复器 ID（去重后进入 <see cref="ModificationPreview.AppliedRepairers"/>）。</param>
public sealed record RepairResult(
    byte[] Frame,
    IReadOnlyList<ModificationIssue> Issues,
    IReadOnlyList<string> Applied)
{
    /// <summary>未改动结果（沿用当前帧）。</summary>
    public static RepairResult Unchanged() => new([], [], []);

    /// <summary>产生一条带修复器 ID 的问题（不修改帧）。</summary>
    /// <param name="severity">级别（Error/Blocker 会终止修复链）。</param>
    /// <param name="repairerId">修复器 ID。</param>
    /// <param name="code">问题码（如 <c>MOD.H2_RAW_UNSUPPORTED</c>）。</param>
    /// <param name="message">说明。</param>
    /// <param name="hint">修复建议（可空）。</param>
    public static RepairResult Issue(
        ModificationIssueSeverity severity,
        string repairerId,
        string code,
        string message,
        string? hint = null) =>
        new([], [new ModificationIssue(severity, code, message, Hint: hint, RepairerId: repairerId)], []);
}

/// <summary>TCP 序号补偿结果（同方向新序号 + 反向 ack 补偿）。</summary>
/// <param name="Sequence">补偿后的序号。</param>
/// <param name="Acknowledgment">补偿后的确认号（原 ack 为 <see langword="null"/> 时为 <see langword="null"/>）。</param>
public readonly record struct SequencePatch(uint Sequence, uint? Acknowledgment);

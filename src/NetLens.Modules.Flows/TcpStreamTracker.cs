namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;

/// <summary>TCP 双向流跟踪：正/反两个方向各一个重组器，按方向路由段并按序号推断方向。</summary>
public sealed class TcpStreamTracker
{
    /// <summary>构造双向跟踪器。</summary>
    public TcpStreamTracker(int maxBufferedBytes = 8 * 1024 * 1024, int keepTail = 64 * 1024)
    {
        Forward = new TcpReassembler(maxBufferedBytes, keepTail);
        Reverse = new TcpReassembler(maxBufferedBytes, keepTail);
    }

    /// <summary>正向（与流首包同向）重组器。</summary>
    public TcpReassembler Forward { get; }

    /// <summary>反向重组器。</summary>
    public TcpReassembler Reverse { get; }

    /// <summary>把段喂入指定方向的重组器。</summary>
    public TcpReassemblyResult OnSegment(FlowDirection direction, TcpSegment segment) =>
        direction == FlowDirection.Reverse ? Reverse.Feed(segment) : Forward.Feed(segment);

    /// <summary>按序号推断所属方向：比较相对两个方向期望序号的 32 位有符号距离，取更近者。</summary>
    public FlowDirection DirectionOf(uint sequence)
    {
        var forwardStarted = Forward.HasStarted;
        var reverseStarted = Reverse.HasStarted;
        if (!reverseStarted)
        {
            return FlowDirection.Forward;
        }

        if (!forwardStarted)
        {
            return FlowDirection.Reverse;
        }

        var forwardDelta = Math.Abs((long)unchecked((int)(sequence - (uint)Forward.NextExpectedSeq)));
        var reverseDelta = Math.Abs((long)unchecked((int)(sequence - (uint)Reverse.NextExpectedSeq)));
        return forwardDelta <= reverseDelta ? FlowDirection.Forward : FlowDirection.Reverse;
    }
}

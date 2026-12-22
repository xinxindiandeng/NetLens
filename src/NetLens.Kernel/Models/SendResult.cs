namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>发送回执（一次 <see cref="SendPlan"/> 的执行结果）。</summary>
/// <param name="PlanId">计划 ID。</param>
/// <param name="Transport">传输方式。</param>
/// <param name="SentCount">成功发送次数。</param>
/// <param name="FailedCount">失败次数。</param>
/// <param name="BytesSent">成功写入的载荷字节数。</param>
/// <param name="Elapsed">耗时。</param>
/// <param name="StoppedOnError">是否因 <c>StopOnError</c> 提前停止。</param>
/// <param name="At">完成时间。</param>
/// <param name="Error">最后一次失败的错误信息（全部成功时为 <c>null</c>）。</param>
public sealed record SendResult(
    Guid PlanId,
    SendTransport Transport,
    int SentCount,
    int FailedCount,
    long BytesSent,
    TimeSpan Elapsed,
    bool StoppedOnError,
    DateTimeOffset At,
    ErrorInfo? Error = null)
{
    /// <summary>是否全部发送成功。</summary>
    public bool IsSuccess => FailedCount == 0 && Error is null;
}

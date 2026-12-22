namespace NetLens.Kernel.Models;

/// <summary>重放选项。</summary>
/// <param name="RepeatCount">每个目标包的发送次数（1–100）。</param>
/// <param name="Interval">重复发送间隔（非负）。</param>
/// <param name="StopOnError">单个目标失败时是否停止剩余目标。</param>
/// <param name="MaxPackets">最多处理的目标数量（1–10000；超出部分计入截断）。</param>
public sealed record ReplayOptions(
    int RepeatCount = 1,
    TimeSpan Interval = default,
    bool StopOnError = false,
    int MaxPackets = 1000);

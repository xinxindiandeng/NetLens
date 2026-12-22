namespace NetLens.Kernel.Models;

using System.Net;
using NetLens.Kernel.Primitives;

/// <summary>一次发送/重放计划。</summary>
/// <param name="Name">计划名称。</param>
/// <param name="Transport">传输方式。</param>
/// <param name="Source">源端点（端口 0 表示系统分配临时端口；TCP 连接发送忽略源端口）。</param>
/// <param name="Target">目标端点。</param>
/// <param name="Payload">发送载荷。</param>
/// <param name="RepeatCount">发送次数（1–1000）。</param>
/// <param name="Interval">两次发送之间的间隔。</param>
/// <param name="StopOnError">失败时是否停止后续发送。</param>
/// <param name="Id">计划 ID（空表示不稳定标识，仅用于回执关联）。</param>
public sealed record SendPlan(
    string Name,
    SendTransport Transport,
    Endpoint Source,
    Endpoint Target,
    byte[] Payload,
    int RepeatCount = 1,
    TimeSpan Interval = default,
    bool StopOnError = false,
    Guid Id = default);

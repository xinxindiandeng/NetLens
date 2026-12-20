namespace NetLens.Modules.Flows;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>单条 HTTP 流的拼装状态（仅由 <see cref="HttpSessionAssembler"/> 访问）。</summary>
internal sealed class HttpFlowState
{
    private readonly HttpDirectionBuffer _forward = new();
    private readonly HttpDirectionBuffer _reverse = new();

    /// <summary>构造流状态。</summary>
    public HttpFlowState(long flowId) => FlowId = flowId;

    /// <summary>流 ID。</summary>
    public long FlowId { get; }

    /// <summary>流首包键（用于确定客户端/服务端端点）。</summary>
    public FlowKey? ReferenceKey { get; set; }

    /// <summary>正向（流首包方向）是否为客户端方向；未知为 <c>null</c>。</summary>
    public bool? ForwardIsClient { get; set; }

    /// <summary>已判定为非 HTTP 流。</summary>
    public bool Ignored { get; set; }

    /// <summary>最近一次解析错误。</summary>
    public string? Error { get; set; }

    /// <summary>已解析但尚未配对的请求。</summary>
    public List<PendingRequest> PendingRequests { get; } = [];

    /// <summary>已完成/收尾的会话。</summary>
    public List<Exchange> Exchanges { get; } = [];

    /// <summary>取指定方向的字节缓冲。</summary>
    public HttpDirectionBuffer Buffer(FlowDirection direction) =>
        direction == FlowDirection.Reverse ? _reverse : _forward;

    /// <summary>指定方向是否为客户端方向。</summary>
    public bool IsClient(FlowDirection direction) =>
        ForwardIsClient == (direction != FlowDirection.Reverse);

    /// <summary>队首待配对请求是否为 HEAD（用于抑制响应体解析）。</summary>
    public bool PendingMethodIsHead() =>
        PendingRequests.Count > 0 && string.Equals(PendingRequests[0].Request.Method, "HEAD", StringComparison.OrdinalIgnoreCase);

    /// <summary>构造连接信息；未知流键返回 <c>null</c>。</summary>
    public ConnectionInfo? BuildConnection()
    {
        if (ReferenceKey is not { } key)
        {
            return null;
        }

        var forwardIsClient = ForwardIsClient ?? true;
        var client = forwardIsClient ? new Endpoint(key.Src, key.SrcPort) : new Endpoint(key.Dst, key.DstPort);
        var server = forwardIsClient ? new Endpoint(key.Dst, key.DstPort) : new Endpoint(key.Src, key.SrcPort);
        return new ConnectionInfo(client, server);
    }

    /// <summary>登记一个已解析请求。</summary>
    public void AddRequest(HttpRequestData request, DateTimeOffset completedAt) =>
        PendingRequests.Add(new PendingRequest(request, completedAt));

    /// <summary>登记一个已解析响应并与队首请求配对；无待配对请求时忽略。</summary>
    public void AddResponse(HttpResponseData response, DateTimeOffset firstByteAt, DateTimeOffset completedAt)
    {
        if (PendingRequests.Count == 0)
        {
            return;
        }

        var pending = PendingRequests[0];
        PendingRequests.RemoveAt(0);
        var request = pending.Request;
        var timing = new ExchangeTiming(
            request.Timestamp,
            RequestSent: NonNegative(pending.CompletedAt - request.Timestamp),
            TimeToFirstByte: NonNegative(firstByteAt - request.Timestamp),
            ContentDownload: NonNegative(completedAt - firstByteAt),
            Total: NonNegative(completedAt - request.Timestamp));
        Exchanges.Add(new Exchange
        {
            FlowId = FlowId,
            Protocol = "http/1.1",
            Origin = ExchangeOrigin.RawReassembled,
            Request = request,
            Response = response,
            Timing = timing,
            Connection = BuildConnection(),
            Error = response.IsComplete ? null : "response-incomplete",
        });
    }

    /// <summary>把全部待配对请求收尾为“无响应”会话。</summary>
    public void FlushPendingAsIncomplete()
    {
        foreach (var pending in PendingRequests)
        {
            var request = pending.Request;
            var end = pending.CompletedAt > request.Timestamp ? pending.CompletedAt : request.Timestamp;
            Exchanges.Add(new Exchange
            {
                FlowId = FlowId,
                Protocol = "http/1.1",
                Origin = ExchangeOrigin.RawReassembled,
                Request = request,
                Timing = new ExchangeTiming(request.Timestamp, RequestSent: end - request.Timestamp, Total: end - request.Timestamp),
                Connection = BuildConnection(),
                Error = "no-response",
            });
        }

        PendingRequests.Clear();
    }

    private static TimeSpan NonNegative(TimeSpan value) => value < TimeSpan.Zero ? TimeSpan.Zero : value;

    /// <summary>待配对请求及其完成时间。</summary>
    public sealed record PendingRequest(HttpRequestData Request, DateTimeOffset CompletedAt);
}

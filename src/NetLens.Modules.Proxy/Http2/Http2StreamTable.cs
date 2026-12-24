namespace NetLens.Modules.Proxy;

/// <summary>HTTP/2 单流观测状态（请求/响应头、消息体、完成时间与截断标记）。</summary>
internal sealed class Http2Stream
{
    public Http2Stream(int streamId) => StreamId = streamId;

    public int StreamId { get; }

    public List<(string Name, string Value)>? RequestHeaders { get; set; }

    public List<(string Name, string Value)>? ResponseHeaders { get; set; }

    public MemoryStream? RequestBody { get; set; }

    public MemoryStream? ResponseBody { get; set; }

    public bool RequestTruncated { get; set; }

    public bool ResponseTruncated { get; set; }

    public bool RequestComplete { get; set; }

    public bool ResponseComplete { get; set; }

    public DateTimeOffset RequestAt { get; set; }

    public DateTimeOffset ResponseAt { get; set; }

    public DateTimeOffset RequestCompletedAt { get; set; }

    public DateTimeOffset ResponseCompletedAt { get; set; }
}

/// <summary>HTTP/2 连接内的流表：限制并发流数，按流 ID 取用/移除，连接关闭时按流 ID 顺序排空。</summary>
internal sealed class Http2StreamTable
{
    private readonly Dictionary<int, Http2Stream> _streams = [];
    private readonly int _maxStreams;

    /// <summary>构造流表。</summary>
    /// <param name="maxStreams">最大并发流数。</param>
    public Http2StreamTable(int maxStreams) => _maxStreams = Math.Max(1, maxStreams);

    /// <summary>当前流数。</summary>
    public int Count => _streams.Count;

    /// <summary>取已有流或新建流；超过并发上限时返回 <c>null</c> 并置 <paramref name="overflow"/>。</summary>
    /// <param name="streamId">流 ID。</param>
    /// <param name="overflow">是否因超过并发上限而拒绝。</param>
    public Http2Stream? GetOrAdd(int streamId, out bool overflow)
    {
        overflow = false;
        if (_streams.TryGetValue(streamId, out var existing))
        {
            return existing;
        }

        if (_streams.Count >= _maxStreams)
        {
            overflow = true;
            return null;
        }

        var stream = new Http2Stream(streamId);
        _streams[streamId] = stream;
        return stream;
    }

    /// <summary>按流 ID 取流。</summary>
    /// <param name="streamId">流 ID。</param>
    /// <param name="stream">流状态。</param>
    public bool TryGet(int streamId, out Http2Stream stream) => _streams.TryGetValue(streamId, out stream!);

    /// <summary>移除流。</summary>
    /// <param name="streamId">流 ID。</param>
    public bool Remove(int streamId) => _streams.Remove(streamId);

    /// <summary>取出全部流并清空（按流 ID 升序）。</summary>
    public List<Http2Stream> Drain()
    {
        var list = new List<Http2Stream>(_streams.Values);
        _streams.Clear();
        list.Sort(static (left, right) => left.StreamId.CompareTo(right.StreamId));
        return list;
    }
}

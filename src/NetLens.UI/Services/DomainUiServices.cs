namespace NetLens.UI.Services;

using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Primitives;
using NetLens.Services.Codec;

// UI 领域界面服务（UI 规范 §26.5）：只做界面侧编排（目录/执行门面、统计聚合与历史、比对与分页、展示投影），
// 不引用 Avalonia 类型、不访问存储/解析模块；具体计算委托应用层用例与既有纯函数。

/// <summary>工具箱界面服务（UI 规范 §26.5）：工具目录解析与执行门面。</summary>
public sealed class ToolboxService
{
    private readonly ListProtocolToolsUseCase _listTools;
    private readonly RunProtocolToolUseCase _run;

    /// <summary>构造工具箱服务。</summary>
    public ToolboxService(ListProtocolToolsUseCase listTools, RunProtocolToolUseCase run)
    {
        ArgumentNullException.ThrowIfNull(listTools);
        ArgumentNullException.ThrowIfNull(run);
        _listTools = listTools;
        _run = run;
    }

    /// <summary>读取工具目录（含实现状态）。</summary>
    public Task<Result<IReadOnlyList<ProtocolToolDto>>> ListAsync(CancellationToken ct) => _listTools.ExecuteAsync(ct);

    /// <summary>执行指定工具。</summary>
    public Task<Result<ProtocolToolResultDto>> RunAsync(string toolId, string? input, CancellationToken ct) =>
        _run.ExecuteAsync(toolId, input, ct);
}

/// <summary>解码器目录界面服务（UI 规范 §26.5）：解码器清单与测试台执行门面。</summary>
public sealed class DecoderCatalogService
{
    private readonly ListDecodersUseCase _list;
    private readonly RunDecoderUseCase _run;

    /// <summary>构造解码器目录服务。</summary>
    public DecoderCatalogService(ListDecodersUseCase list, RunDecoderUseCase run)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(run);
        _list = list;
        _run = run;
    }

    /// <summary>读取内置解码器清单。</summary>
    public Task<Result<IReadOnlyList<DecoderDto>>> ListAsync(CancellationToken ct) => _list.ExecuteAsync(ct);

    /// <summary>执行单次解码/编码。</summary>
    public Task<Result<DecoderResultDto>> RunAsync(string decoderId, string? input, bool encode, CancellationToken ct) =>
        _run.ExecuteAsync(decoderId, input, encode, ct);
}

/// <summary>
/// 包展示投影服务（UI 规范 §26.5）：把协议树详情 DTO 投影为多行文本；
/// 只读、按包缓存最近 N 条（仅复用同一 DTO 实例，避免详情刷新后命中陈旧文本）。
/// </summary>
public sealed class PacketPresentationService
{
    private const int DefaultCapacity = 16;

    private readonly Dictionary<long, (PacketDetailDto Detail, string Text)> _cache = [];
    private readonly Queue<long> _order = [];
    private readonly int _capacity;

    /// <summary>构造展示投影服务。</summary>
    /// <param name="cacheCapacity">缓存包数上限（默认 16）。</param>
    public PacketPresentationService(int cacheCapacity = DefaultCapacity)
    {
        if (cacheCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(cacheCapacity), "缓存上限必须为正整数。");
        }

        _capacity = cacheCapacity;
    }

    /// <summary>当前缓存条数。</summary>
    public int CachedCount => _cache.Count;

    /// <summary>把包详情 DTO 渲染成多行文本。</summary>
    /// <param name="detail">包详情 DTO。</param>
    public string FormatDetail(PacketDetailDto detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        if (_cache.TryGetValue(detail.Id, out var cached) && ReferenceEquals(cached.Detail, detail))
        {
            return cached.Text;
        }

        var text = PacketTextFormatter.FormatDetail(detail);
        if (!_cache.ContainsKey(detail.Id))
        {
            _order.Enqueue(detail.Id);
        }

        _cache[detail.Id] = (detail, text);
        while (_cache.Count > _capacity)
        {
            _cache.Remove(_order.Dequeue());
        }

        return text;
    }

    /// <summary>清空缓存。</summary>
    public void Clear()
    {
        _cache.Clear();
        _order.Clear();
    }
}

/// <summary>流量统计界面服务（UI 规范 §26.5）：聚合当前包列表并按环形历史保留最近 N 次结果。</summary>
internal sealed class TrafficStatsService
{
    /// <summary>环形历史默认容量。</summary>
    public const int DefaultHistoryCapacity = 32;

    private readonly LinkedList<TrafficStatsSummary> _history = new();
    private readonly int _capacity;

    /// <summary>构造流量统计服务。</summary>
    /// <param name="historyCapacity">环形历史容量（默认 32）。</param>
    public TrafficStatsService(int historyCapacity = DefaultHistoryCapacity)
    {
        if (historyCapacity <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(historyCapacity), "历史容量必须为正整数。");
        }

        _capacity = historyCapacity;
    }

    /// <summary>最近统计结果（旧在前，最多 <see cref="DefaultHistoryCapacity"/> 条或构造容量）。</summary>
    public IReadOnlyList<TrafficStatsSummary> History => [.. _history];

    /// <summary>计算并记入环形历史（超过容量淘汰最旧一条）。</summary>
    public TrafficStatsSummary Record(IEnumerable<PacketRowDto>? packets)
    {
        var summary = TrafficStatsSummary.Compute(packets);
        _history.AddLast(summary);
        while (_history.Count > _capacity)
        {
            _history.RemoveFirst();
        }

        return summary;
    }

    /// <summary>清空历史。</summary>
    public void Clear() => _history.Clear();
}

/// <summary>封包比对界面服务（UI 规范 §26.5）：封装差异计算与差异块分页（纯函数，无状态）。</summary>
internal static class PacketCompareService
{
    /// <summary>差异块默认分页大小。</summary>
    public const int DefaultPageSize = 20;

    /// <summary>比对（按行 LCS 差异）。</summary>
    public static LineDiff.DiffResult Compare(string? left, string? right) => LineDiff.Compare(left, right);

    /// <summary>按页切分差异块（页号从 0 起，越界自动夹取）。</summary>
    public static DiffPage Page(LineDiff.DiffResult result, int pageIndex, int pageSize = DefaultPageSize)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (pageSize <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), "每页条数必须为正整数。");
        }

        var total = result.Blocks.Count;
        var pageCount = total == 0 ? 1 : (total + pageSize - 1) / pageSize;
        var index = Math.Clamp(pageIndex, 0, pageCount - 1);
        var blocks = total == 0
            ? Array.Empty<LineDiff.DiffBlock>()
            : result.Blocks.Skip(index * pageSize).Take(pageSize).ToArray();
        return new DiffPage(blocks, index, pageCount, total);
    }

    /// <summary>差异块分页结果。</summary>
    internal sealed record DiffPage(IReadOnlyList<LineDiff.DiffBlock> Blocks, int PageIndex, int PageCount, int TotalBlocks);
}

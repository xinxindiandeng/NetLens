namespace NetLens.Services.Filtering;

using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Dissection;
using NetLens.Services.Search;

/// <summary>
/// 过滤与搜索服务（主文档 §5 定义）：把显示过滤器编译与包/流/字段搜索收口为一个入口。
/// <para>
/// 编译侧始终可用（参数化构造时无存储依赖）；搜索侧需要会话存储（构造时提供 <see cref="ISessionStore"/>），
/// 索引/日志/时钟可选。组合根只注册本服务，<see cref="SearchService"/> 不再单独暴露给用例，
/// 对应 §5.1 R3「检索唯一」。
/// </para>
/// </summary>
public sealed class FilterSearchService
{
    private readonly DisplayFilterService _filters;
    private readonly SearchService? _search;

    /// <summary>构造仅支持过滤器编译的服务（无会话存储依赖，供只需编译过滤器的用例使用）。</summary>
    public FilterSearchService()
    {
        _filters = new DisplayFilterService();
    }

    /// <summary>构造完整服务（过滤器编译 + 会话内搜索）。</summary>
    /// <param name="store">会话存储（搜索必需）。</param>
    /// <param name="pipeline">解析管线（负载/字段搜索与预过滤需要）。</param>
    /// <param name="index">可选搜索索引（缺省时始终全量扫描）。</param>
    /// <param name="log">日志接收器。</param>
    /// <param name="clock">时钟。</param>
    public FilterSearchService(
        ISessionStore store,
        DissectorPipeline? pipeline = null,
        ISearchIndex? index = null,
        ILogSink? log = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _filters = new DisplayFilterService();
        _search = new SearchService(store, pipeline, index, log, clock);
    }

    /// <summary>编译显示过滤器表达式；失败返回 <see cref="ErrorKind.Validation"/>（错误码来自 <c>FilterError.Code</c>）。</summary>
    public Result<ICompiledFilter> Compile(string expression) => _filters.Compile(expression);

    /// <summary>按请求搜索并流式返回命中（需要会话存储）。</summary>
    public IAsyncEnumerable<SearchHit> SearchAsync(SearchRequest request, IProgress<int>? progress, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequireSearch().SearchAsync(request, progress, ct);
    }

    /// <summary>查找包 ID 大于 <paramref name="afterPacketId"/> 的下一条命中；没有返回 <c>null</c>。</summary>
    public Task<SearchHit?> FindNextAsync(SearchRequest request, long afterPacketId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequireSearch().FindNextAsync(request, afterPacketId, ct);
    }

    /// <summary>统计命中数（受 <see cref="SearchRequest.MaxResults"/> 上限约束）。</summary>
    public Task<int> CountAsync(SearchRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return RequireSearch().CountAsync(request, ct);
    }

    private SearchService RequireSearch() =>
        _search ?? throw new InvalidOperationException("FilterSearchService 未配置会话存储，仅支持过滤器编译。");
}

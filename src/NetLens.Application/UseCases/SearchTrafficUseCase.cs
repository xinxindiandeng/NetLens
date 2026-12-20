namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Filtering;
using NetLens.Services.Search;

/// <summary>搜索命令（会话内包级搜索；可附带显示过滤器预过滤与「下一条」起点）。</summary>
public sealed record SearchTrafficCommand(
    long SessionId,
    string Text,
    SearchMode Mode = SearchMode.Substring,
    bool CaseSensitive = false,
    SearchScope Scope = SearchScope.Payload,
    string? Protocol = null,
    string? Filter = null,
    string? Field = null,
    int MaxResults = 10000,
    long? AfterPacketId = null,
    int ContextBytes = 48);

/// <summary>用例：会话内搜索（子串/整词/正则/十六进制/字段精确），返回命中列表与是否截断。</summary>
public sealed class SearchTrafficUseCase
{
    private readonly SearchService _search;
    private readonly UseCaseRunner _runner;
    private readonly DisplayFilterService _filters;

    /// <summary>构造搜索用例。</summary>
    public SearchTrafficUseCase(SearchService search, UseCaseRunner runner, DisplayFilterService? filters = null)
    {
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(runner);
        _search = search;
        _runner = runner;
        _filters = filters ?? new DisplayFilterService();
    }

    /// <summary>执行搜索；输入非法/过滤器错误返回 Validation 失败，不抛异常。</summary>
    public Task<Result<SearchResultDto>> ExecuteAsync(SearchTrafficCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "search-traffic",
            token => RunAsync(command, token),
            ct);
    }

    private async Task<Result<SearchResultDto>> RunAsync(SearchTrafficCommand command, CancellationToken ct)
    {
        if (command.SessionId <= 0)
        {
            return Result<SearchResultDto>.Failure(new ErrorInfo(ErrorKind.Validation, "app.search.invalid_session", $"会话 ID 非法：{command.SessionId}。"));
        }

        if (command.MaxResults <= 0)
        {
            return Result<SearchResultDto>.Failure(new ErrorInfo(ErrorKind.Validation, "app.search.invalid_limit", $"最大命中数必须为正整数：{command.MaxResults}。"));
        }

        ICompiledFilter? preFilter = null;
        if (!string.IsNullOrWhiteSpace(command.Filter))
        {
            var compiled = _filters.Compile(command.Filter);
            if (!compiled.IsSuccess)
            {
                return Result<SearchResultDto>.Failure(compiled.Error!);
            }

            preFilter = compiled.Value;
        }

        var request = BuildRequest(command, preFilter);
        var hits = new List<SearchHit>();
        if (command.AfterPacketId is { } after)
        {
            var next = await _search.FindNextAsync(request, after, ct).ConfigureAwait(false);
            if (next is not null)
            {
                hits.Add(next);
            }
        }
        else
        {
            await foreach (var hit in _search.SearchAsync(request, null, ct).ConfigureAwait(false))
            {
                hits.Add(hit);
                if (hits.Count > command.MaxResults)
                {
                    break;
                }
            }
        }

        var truncated = hits.Count > command.MaxResults;
        if (truncated)
        {
            hits.RemoveRange(command.MaxResults, hits.Count - command.MaxResults);
        }

        var dtos = new List<SearchHitDto>(hits.Count);
        foreach (var hit in hits)
        {
            dtos.Add(DtoMapper.ToDto(hit));
        }

        return Result<SearchResultDto>.Success(new SearchResultDto(dtos, dtos.Count, truncated));
    }

    private static SearchRequest BuildRequest(SearchTrafficCommand command, ICompiledFilter? preFilter)
    {
        var probeLimit = command.MaxResults == int.MaxValue ? int.MaxValue : command.MaxResults + 1;
        return new SearchRequest
        {
            SessionId = command.SessionId,
            Text = command.Text ?? string.Empty,
            Mode = command.Mode,
            CaseSensitive = command.CaseSensitive,
            Scope = command.Scope,
            Protocols = string.IsNullOrWhiteSpace(command.Protocol) ? null : [command.Protocol.Trim()],
            PreFilter = preFilter,
            Field = string.IsNullOrWhiteSpace(command.Field) ? null : command.Field.Trim(),
            MaxResults = probeLimit,
            ContextBytes = command.ContextBytes,
        };
    }
}

namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;

/// <summary>用例：只读查看包内文件的美化视图（只排版不改语义；非法 UTF-8 仍按二进制拒绝）。</summary>
public sealed class ReadDecodedMiniProgramFileUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public ReadDecodedMiniProgramFileUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>读取并排版文件内容。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="relativePath">包内相对路径。</param>
    /// <param name="maxBytes">最大读取字节数（≤0 用默认值）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<MiniProgramDecodedTextDto>> ExecuteAsync(string packageId, string relativePath, int maxBytes, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-decoded",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(packageId))
                {
                    return Result<MiniProgramDecodedTextDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_package", "包标识不能为空。"));
                }

                if (string.IsNullOrWhiteSpace(relativePath))
                {
                    return Result<MiniProgramDecodedTextDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_path", "包内文件路径不能为空。"));
                }

                try
                {
                    var decoded = await _packages.ReadDecodedAsync(packageId, relativePath, maxBytes, token).ConfigureAwait(false);
                    return Result<MiniProgramDecodedTextDto>.Success(new MiniProgramDecodedTextDto(
                        decoded.RelativePath,
                        decoded.Kind.ToString(),
                        decoded.Text,
                        decoded.Formatted,
                        decoded.Truncated,
                        decoded.Notice));
                }
                catch (WxapkgException ex)
                {
                    return Result<MiniProgramDecodedTextDto>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

/// <summary>用例：静态风险扫描（只读已解包产物，不执行任何包内代码）。</summary>
public sealed class ScanMiniProgramRisksUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramInspector _inspector;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="inspector">包检查器。</param>
    public ScanMiniProgramRisksUseCase(UseCaseRunner runner, MiniProgramInspector inspector)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(inspector);
        _runner = runner;
        _inspector = inspector;
    }

    /// <summary>扫描包内文本类文件，返回命中规则条目。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<MiniProgramRiskDto>>> ExecuteAsync(string packageId, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-risks",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(packageId))
                {
                    return Result<IReadOnlyList<MiniProgramRiskDto>>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_package", "包标识不能为空。"));
                }

                try
                {
                    var risks = await _inspector.ScanRisksAsync(packageId, token).ConfigureAwait(false);
                    IReadOnlyList<MiniProgramRiskDto> items =
                    [
                        .. risks.Select(risk => new MiniProgramRiskDto(risk.RuleId, risk.Level.ToString(), risk.File, risk.Summary, risk.Evidence)),
                    ];
                    return Result<IReadOnlyList<MiniProgramRiskDto>>.Success(items);
                }
                catch (WxapkgException ex)
                {
                    return Result<IReadOnlyList<MiniProgramRiskDto>>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

/// <summary>用例：扫描本机常见位置的小程序包（只读，不复制、不改微信目录）。</summary>
public sealed class DiscoverMiniProgramSourcesUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramSourceService _sources;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="sources">来源发现服务。</param>
    public DiscoverMiniProgramSourcesUseCase(UseCaseRunner runner, MiniProgramSourceService sources)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(sources);
        _runner = runner;
        _sources = sources;
    }

    /// <summary>扫描并返回候选包（按修改时间倒序）。</summary>
    /// <param name="roots">扫描根目录；空或 <c>null</c> 时用常见位置。</param>
    /// <param name="maxFiles">最多返回数量（≤0 用默认值）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<MiniProgramSourceDto>>> ExecuteAsync(IReadOnlyList<string>? roots, int maxFiles, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-sources",
            token =>
            {
                var items = _sources.Discover(roots, maxFiles <= 0 ? 200 : maxFiles, token)
                    .Select(source => new MiniProgramSourceDto(
                        source.Path,
                        Path.GetFileName(source.Path),
                        source.AppId,
                        source.Version,
                        source.SizeBytes,
                        source.ModifiedAt,
                        source.Format))
                    .ToList();
                return Task.FromResult(Result<IReadOnlyList<MiniProgramSourceDto>>.Success(items));
            },
            ct);
}

/// <summary>用例：按 Referer 把抓包事务归属到小程序（只读；未带 <c>servicewechat.com</c> Referer 的请求不猜归属）。</summary>
public sealed class FindMiniProgramTrafficUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramTrafficService _traffic;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="traffic">流量归属服务。</param>
    public FindMiniProgramTrafficUseCase(UseCaseRunner runner, MiniProgramTrafficService traffic)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(traffic);
        _runner = runner;
        _traffic = traffic;
    }

    /// <summary>查询归属到小程序的事务。</summary>
    /// <param name="sessionId">会话 ID（可空 = 最近会话）。</param>
    /// <param name="appId">限定 appid（可空 = 所有小程序）。</param>
    /// <param name="maxHits">最多返回条数（≤0 用默认值）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<MiniProgramTrafficHitDto>>> ExecuteAsync(long? sessionId, string? appId, int maxHits, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-traffic",
            async token =>
            {
                var hits = await _traffic.FindAsync(
                    sessionId,
                    string.IsNullOrWhiteSpace(appId) ? null : appId.Trim(),
                    maxHits <= 0 ? 50 : maxHits,
                    token).ConfigureAwait(false);
                IReadOnlyList<MiniProgramTrafficHitDto> items =
                [
                    .. hits.Select(hit => new MiniProgramTrafficHitDto(
                        hit.ExchangeId,
                        hit.SessionId,
                        hit.AppId,
                        hit.Version,
                        hit.Method,
                        hit.Url,
                        hit.StatusCode,
                        hit.Timestamp)),
                ];
                return Result<IReadOnlyList<MiniProgramTrafficHitDto>>.Success(items);
            },
            ct);
}

/// <summary>用例：按保留策略清理旧包（超量或超龄的包记录与产物一并删除，返回被删包标识）。</summary>
public sealed class ApplyMiniProgramRetentionUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public ApplyMiniProgramRetentionUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>执行清理（保留最新的 <paramref name="maxPackages"/> 个；<paramref name="maxAgeDays"/> &gt; 0 时同时删除超龄包）。</summary>
    /// <param name="maxPackages">保留下限（&lt; 0 按 0 处理）。</param>
    /// <param name="maxAgeDays">最大保留天数（≤0 表示不按时间清理）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<string>>> ExecuteAsync(int maxPackages, int maxAgeDays, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-retention",
            async token =>
            {
                try
                {
                    var deleted = await _packages.ApplyRetentionAsync(
                        new MiniProgramRetentionPolicy(Math.Max(0, maxPackages), Math.Max(0, maxAgeDays)),
                        token).ConfigureAwait(false);
                    return Result<IReadOnlyList<string>>.Success(deleted);
                }
                catch (WxapkgException ex)
                {
                    return Result<IReadOnlyList<string>>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

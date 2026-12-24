namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;

/// <summary>用例：列出已导入的小程序包（未确认合规授权时返回 <c>WX-2005</c>）。</summary>
public sealed class ListMiniProgramPackagesUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public ListMiniProgramPackagesUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>执行列表查询。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<MiniProgramPackageDto>>> ExecuteAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-list",
            async token =>
            {
                try
                {
                    var packages = await _packages.ListAsync(token).ConfigureAwait(false);
                    IReadOnlyList<MiniProgramPackageDto> items = packages.Select(MiniProgramMapper.ToDto).ToList();
                    return Result<IReadOnlyList<MiniProgramPackageDto>>.Success(items);
                }
                catch (WxapkgException ex)
                {
                    return Result<IReadOnlyList<MiniProgramPackageDto>>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

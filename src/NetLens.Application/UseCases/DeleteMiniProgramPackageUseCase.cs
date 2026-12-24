namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;

/// <summary>用例：删除已导入的小程序包记录与解包产物（只清 <c>data/wechat</c> 内）。</summary>
public sealed class DeleteMiniProgramPackageUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public DeleteMiniProgramPackageUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>执行删除（包记录不存在返回 <c>WX-2003</c>，未授权返回 <c>WX-2005</c>）。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> ExecuteAsync(string packageId, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-delete",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(packageId))
                {
                    return Result<bool>.Failure(new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_package", "包标识不能为空。"));
                }

                try
                {
                    await _packages.DeleteAsync(packageId, token).ConfigureAwait(false);
                    return Result<bool>.Success(true);
                }
                catch (WxapkgException ex)
                {
                    return Result<bool>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

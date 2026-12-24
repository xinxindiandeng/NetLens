namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;

/// <summary>用例：导入微信/小程序离线包（只探测格式，不解包）；失败按 <c>WX-*</c> 码返回。</summary>
public sealed class ImportMiniProgramPackageUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public ImportMiniProgramPackageUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>执行导入。</summary>
    /// <param name="path">源包路径。</param>
    /// <param name="appId">显式 appid（加密包必需）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<MiniProgramPackageDto>> ExecuteAsync(string? path, string? appId, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-import",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(path))
                {
                    return Result<MiniProgramPackageDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_path", "包路径不能为空。"));
                }

                try
                {
                    var package = await _packages.ImportAsync(path, appId, token).ConfigureAwait(false);
                    return Result<MiniProgramPackageDto>.Success(ToDto(package));
                }
                catch (WxapkgException ex)
                {
                    return Result<MiniProgramPackageDto>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);

    private static MiniProgramPackageDto ToDto(MiniProgramPackage package) => new(
        package.Id,
        package.DisplayName ?? package.Id,
        package.SourcePath,
        package.Format.ToString(),
        package.Status,
        package.SizeBytes,
        package.FileCount,
        package.AppId,
        package.ErrorCode,
        package.ModifiedAt);
}

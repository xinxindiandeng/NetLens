namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;

/// <summary>用例：解密（如需）+ 解包已导入的小程序包；失败按 <c>WX-*</c> 码返回（绝不解密成功却静默产出半成品）。</summary>
public sealed class UnpackMiniProgramPackageUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public UnpackMiniProgramPackageUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>执行解包。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="appId">解密用 appid（可空，明文包忽略）。</param>
    /// <param name="overwrite">产物目录已存在时是否覆盖。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<UnpackPackageResultDto>> ExecuteAsync(string packageId, string? appId, bool overwrite, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-unpack",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(packageId))
                {
                    return Result<UnpackPackageResultDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_package", "包标识不能为空。"));
                }

                try
                {
                    var options = new UnpackOptions(AppId: appId, Overwrite: overwrite);
                    var result = await _packages.UnpackAsync(packageId, options, token).ConfigureAwait(false);
                    return Result<UnpackPackageResultDto>.Success(new UnpackPackageResultDto(
                        result.PackageId,
                        result.OutputDir,
                        result.FileCount,
                        result.TotalBytes,
                        result.Decrypted,
                        result.Warnings,
                        result.ManifestPath));
                }
                catch (WxapkgException ex)
                {
                    return Result<UnpackPackageResultDto>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;

/// <summary>用例：列出已解包小程序的产物文件（读取 <c>manifest.json</c>；未解包返回 <c>WX-2003</c>）。</summary>
public sealed class ListMiniProgramFilesUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public ListMiniProgramFilesUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>执行产物文件列表查询。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<MiniProgramFileDto>>> ExecuteAsync(string packageId, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-files",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(packageId))
                {
                    return Result<IReadOnlyList<MiniProgramFileDto>>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_package", "包标识不能为空。"));
                }

                try
                {
                    var manifest = await _packages.GetManifestAsync(packageId, token).ConfigureAwait(false);
                    IReadOnlyList<MiniProgramFileDto> files = manifest.Files
                        .Select(file => new MiniProgramFileDto(
                            file.Path,
                            file.Size,
                            file.Sha256,
                            MiniProgramFileKinds.Classify(file.Path).ToString()))
                        .ToList();
                    return Result<IReadOnlyList<MiniProgramFileDto>>.Success(files);
                }
                catch (WxapkgException ex)
                {
                    return Result<IReadOnlyList<MiniProgramFileDto>>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;

/// <summary>用例：只读查看包内单个文件内容（仅允许产物清单登记的相对路径；越界按 <c>WX-3004</c> 拒绝）。</summary>
public sealed class ReadMiniProgramFileUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly MiniProgramPackageService _packages;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="packages">包门面服务。</param>
    public ReadMiniProgramFileUseCase(UseCaseRunner runner, MiniProgramPackageService packages)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(packages);
        _runner = runner;
        _packages = packages;
    }

    /// <summary>读取文件内容（默认上限 1 MB，硬上限 4 MB，截断时置 <see cref="MiniProgramFileContentDto.Truncated"/>）。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="relativePath">包内相对路径。</param>
    /// <param name="maxBytes">最大读取字节数（≤0 用默认值）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<MiniProgramFileContentDto>> ExecuteAsync(string packageId, string relativePath, int maxBytes, CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-file",
            async token =>
            {
                if (string.IsNullOrWhiteSpace(packageId))
                {
                    return Result<MiniProgramFileContentDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_package", "包标识不能为空。"));
                }

                if (string.IsNullOrWhiteSpace(relativePath))
                {
                    return Result<MiniProgramFileContentDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.wechat.empty_path", "包内文件路径不能为空。"));
                }

                try
                {
                    var content = await _packages.ReadFileAsync(packageId, relativePath, maxBytes, token).ConfigureAwait(false);
                    return Result<MiniProgramFileContentDto>.Success(new MiniProgramFileContentDto(
                        content.RelativePath,
                        content.Kind.ToString(),
                        content.IsText,
                        content.Text,
                        content.Truncated,
                        content.SizeBytes,
                        content.Sha256));
                }
                catch (WxapkgException ex)
                {
                    return Result<MiniProgramFileContentDto>.Failure(new ErrorInfo(ErrorKind.Validation, ex.Code, ex.Message));
                }
            },
            ct);
}

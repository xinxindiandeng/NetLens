namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Codec;

/// <summary>封包比对命令（按行差异 + 差异块分页）。</summary>
/// <param name="Left">左侧文本。</param>
/// <param name="Right">右侧文本。</param>
/// <param name="PageIndex">页号（0 起，越界自动夹取）。</param>
/// <param name="PageSize">每页差异块数（1–200）。</param>
public sealed record ComparePacketsCommand(
    string? Left,
    string? Right,
    int PageIndex = 0,
    int PageSize = PacketCompareService.DefaultPageSize);

/// <summary>用例：封包比对（§6.1 表尾 <c>ComparePacketsUseCase</c>）；计算委托 <see cref="PacketCompareService"/>，只做参数校验与 DTO 映射。</summary>
public sealed class ComparePacketsUseCase
{
    /// <summary>每页差异块上限。</summary>
    public const int MaxPageSize = 200;

    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    public ComparePacketsUseCase(UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>执行比对并返回指定页的差异块；页大小非法返回校验失败。</summary>
    /// <param name="command">比对命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PacketCompareDto>> ExecuteAsync(ComparePacketsCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "compare-packets",
            token =>
            {
                token.ThrowIfCancellationRequested();
                if (command.PageSize is < 1 or > MaxPageSize)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.compare.invalid_page_size", $"每页差异块数非法：{command.PageSize}（应在 1–{MaxPageSize}）。"));
                }

                var result = PacketCompareService.Compare(command.Left, command.Right);
                var page = PacketCompareService.Page(result, command.PageIndex, command.PageSize);
                var blocks = page.Blocks
                    .Select(block => new DiffBlockDto(
                        block.Kind == LineDiff.BlockKind.Change ? "change" : "equal",
                        block.LeftStart,
                        block.LeftCount,
                        block.RightStart,
                        block.RightCount))
                    .ToList();
                return Task.FromResult(Result<PacketCompareDto>.Success(new PacketCompareDto(
                    result.Identical,
                    result.Added,
                    result.Removed,
                    page.PageIndex,
                    page.PageCount,
                    page.TotalBlocks,
                    blocks)));
            },
            ct);
    }
}

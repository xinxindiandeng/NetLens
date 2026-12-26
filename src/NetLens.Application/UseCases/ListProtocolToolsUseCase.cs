namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Primitives;
using NetLens.Services.Toolbox;

/// <summary>用例：列出协议工具箱条目（含「规划中」标记）。</summary>
public sealed class ListProtocolToolsUseCase
{
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    public ListProtocolToolsUseCase(UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>执行查询。</summary>
    public Task<Result<IReadOnlyList<ProtocolToolDto>>> ExecuteAsync(CancellationToken ct) =>
        _runner.RunAsync<IReadOnlyList<ProtocolToolDto>>(
            "list-protocol-tools",
            _ => Task.FromResult(Result<IReadOnlyList<ProtocolToolDto>>.Success(
                [.. ToolboxFacade.ListTools().Select(tool => new ProtocolToolDto(tool.Id, tool.Family, tool.Name, tool.Hint, tool.Implemented))])),
            ct);
}

namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Toolbox;

/// <summary>用例：执行一个协议工具；输入非法或工具未实现时返回中文原因的 Validation 失败。</summary>
public sealed class RunProtocolToolUseCase
{
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    public RunProtocolToolUseCase(UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _runner = runner;
    }

    /// <summary>执行工具：<paramref name="toolId"/> 见 <see cref="ProtocolToolCatalog"/>。</summary>
    public Task<Result<ProtocolToolResultDto>> ExecuteAsync(string toolId, string? input, CancellationToken ct) =>
        _runner.RunAsync(
            "run-protocol-tool",
            _ =>
            {
                try
                {
                    var output = ProtocolToolbox.Execute(toolId, input ?? string.Empty);
                    return Task.FromResult(Result<ProtocolToolResultDto>.Success(new ProtocolToolResultDto(toolId, output)));
                }
                catch (FormatException ex)
                {
                    return Task.FromResult(Result<ProtocolToolResultDto>.Failure(
                        new ErrorInfo(ErrorKind.Validation, "app.tool.invalid_input", ex.Message)));
                }
            },
            ct);
}

namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>执行一个工具箱工具的命令。</summary>
/// <param name="ToolId">工具标识（见 <see cref="IToolboxCatalog"/>）。</param>
/// <param name="Input">工具输入文本。</param>
public sealed record RunToolCommand(string ToolId, string? Input);

/// <summary>
/// 用例：通过内核工具执行契约 <see cref="IToolInvoker"/> 执行工具箱工具（§6.1 <c>RunToolUseCase</c>）；
/// 输入非法 / 工具未实现返回 <see cref="ErrorKind.Validation"/> 中文原因，不输出到控制台。
/// </summary>
public sealed class RunToolUseCase
{
    private readonly IToolInvoker _invoker;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="invoker">工具执行契约实现（M22 工具箱模块）。</param>
    /// <param name="runner">用例执行器。</param>
    public RunToolUseCase(IToolInvoker invoker, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(invoker);
        ArgumentNullException.ThrowIfNull(runner);
        _invoker = invoker;
        _runner = runner;
    }

    /// <summary>执行工具并返回格式化输出。</summary>
    /// <param name="command">执行命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<ProtocolToolResultDto>> ExecuteAsync(RunToolCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "run-tool",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(command.ToolId))
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.tool.invalid_input", "工具标识不能为空。"));
                }

                try
                {
                    var output = await _invoker.InvokeAsync(new ToolboxInvokeRequest(command.ToolId.Trim(), command.Input ?? string.Empty), token).ConfigureAwait(false);
                    return Result<ProtocolToolResultDto>.Success(new ProtocolToolResultDto(command.ToolId.Trim(), output));
                }
                catch (FormatException ex)
                {
                    throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.tool.invalid_input", ex.Message));
                }
            },
            ct);
    }
}

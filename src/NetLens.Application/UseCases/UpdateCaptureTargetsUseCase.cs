namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Application.Mapping;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Applications;

/// <summary>
/// 会话中更新应用抓包目标命令：目标与排除项仍按选择器 / AppId 解析（与启动时一致），
/// 只替换进行中抓包的有效范围，不停止抓包、不改变已有包与序号。
/// </summary>
/// <param name="SessionId">正在抓包的会话 ID（正整数）。</param>
/// <param name="Selectors">包含目标选择器（序号 / <c>#序号</c> / <c>pid:&lt;PID&gt;</c> / 名称 / 路径）。</param>
/// <param name="AppIds">包含目标 AppId（按应用身份覆盖全部实例与未来新实例）。</param>
/// <param name="ExcludeSelectors">排除目标选择器（与包含选择器语法一致）。</param>
/// <param name="ExcludeAppIds">排除目标 AppId（按应用身份排除全部实例与未来新实例）。</param>
/// <param name="IncludeChildren">是否包含目标进程的子进程树（深度 ≤8）。</param>
public sealed record UpdateCaptureTargetsCommand(
    long SessionId,
    IReadOnlyList<string>? Selectors = null,
    IReadOnlyList<string>? AppIds = null,
    IReadOnlyList<string>? ExcludeSelectors = null,
    IReadOnlyList<string>? ExcludeAppIds = null,
    bool IncludeChildren = false);

/// <summary>
/// 用例：会话中增删/替换应用抓包目标（不停止抓包、不改变已有包序号）。
/// 只编排应用抓包服务并映射 DTO；会话活动性、应用模式与选择校验错误均由服务返回。
/// </summary>
public sealed class UpdateCaptureTargetsUseCase
{
    private readonly AppCaptureService _apps;
    private readonly UseCaseRunner _runner;

    /// <summary>构造会话中目标热更新用例。</summary>
    /// <param name="apps">应用抓包编排服务。</param>
    /// <param name="runner">用例执行器（统一异常分类与结果日志）。</param>
    public UpdateCaptureTargetsUseCase(AppCaptureService apps, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(runner);
        _apps = apps;
        _runner = runner;
    }

    /// <summary>
    /// 解析新目标并原子替换到指定会话的进行中抓包；会话 ID 非法返回 <c>app.capture.invalid_session</c>（Validation），
    /// 选择冲突/未找到/会话未在抓包/非按应用抓包等返回服务侧结构化错误。
    /// </summary>
    /// <param name="command">更新命令（<c>null</c> 或会话 ID 非正视为非法）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<CaptureScopeUpdateDto>> ExecuteAsync(UpdateCaptureTargetsCommand? command, CancellationToken ct) =>
        _runner.RunAsync(
            "update-capture-targets",
            async token =>
            {
                if (command is null || command.SessionId <= 0)
                {
                    var sessionId = command?.SessionId ?? 0;
                    return Result<CaptureScopeUpdateDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_session",
                        $"会话 ID 非法：{sessionId}。"));
                }

                var selection = new AppCaptureSelection(
                    command.Selectors,
                    command.AppIds,
                    command.ExcludeSelectors,
                    command.ExcludeAppIds,
                    command.IncludeChildren);
                var updated = await _apps.UpdateTargetsAsync(command.SessionId, selection, token).ConfigureAwait(false);
                return updated.IsSuccess
                    ? Result<CaptureScopeUpdateDto>.Success(AppCaptureMapper.ToDto(updated.Value!))
                    : Result<CaptureScopeUpdateDto>.Failure(updated.Error!);
            },
            ct);
}

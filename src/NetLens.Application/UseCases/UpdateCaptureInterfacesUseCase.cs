namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Capture;

/// <summary>
/// 用例：抓包过程中热增加 / 热移除采集网卡（F199 网卡增减热更新）。
/// 只编排网卡解析与抓包服务；会话是否多网卡、是否已是最后一张等校验由服务返回结构化错误。
/// </summary>
public sealed class UpdateCaptureInterfacesUseCase
{
    private readonly CaptureService _capture;
    private readonly NetworkInterfaceService _interfaces;
    private readonly UseCaseRunner _runner;

    /// <summary>构造网卡增减热更新用例。</summary>
    /// <param name="capture">抓包服务（提供运行中多网卡会话的热增删入口）。</param>
    /// <param name="interfaces">网络接口服务（加入时把选择器解析为设备 ID 与名称）。</param>
    /// <param name="runner">用例执行器（统一异常分类与结果日志）。</param>
    public UpdateCaptureInterfacesUseCase(CaptureService capture, NetworkInterfaceService interfaces, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(interfaces);
        ArgumentNullException.ThrowIfNull(runner);
        _capture = capture;
        _interfaces = interfaces;
        _runner = runner;
    }

    /// <summary>
    /// 对运行中的多网卡会话热增加（<paramref name="attach"/>）或热移除一张采集网卡，不中断会话。
    /// 会话 ID 非法返回 <c>app.capture.invalid_session</c>；选择器为空返回 <c>app.capture.invalid_interface</c>；
    /// 其余错误（非多网卡会话 / 网卡不属于该会话 / 最后一张不可移除 / 源打开失败）由服务返回。
    /// </summary>
    /// <param name="sessionId">运行中的多网卡会话 ID。</param>
    /// <param name="selector">增加时为网卡选择器（序号 / 设备 ID / 名称）；移除时为设备 ID。</param>
    /// <param name="attach"><c>true</c> 热加入，<c>false</c> 热移除。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> ExecuteAsync(long sessionId, string? selector, bool attach, CancellationToken ct) =>
        _runner.RunAsync(
            "update-capture-interfaces",
            async token =>
            {
                if (sessionId <= 0)
                {
                    return Result<bool>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_session",
                        $"会话 ID 非法：{sessionId}。"));
                }

                if (string.IsNullOrWhiteSpace(selector))
                {
                    return Result<bool>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_interface",
                        "网卡选择器不能为空。"));
                }

                var text = selector.Trim();
                if (!attach)
                {
                    return await _capture.RemoveCaptureInterfaceAsync(sessionId, text, token).ConfigureAwait(false);
                }

                var resolved = _interfaces.Resolve(text);
                if (!resolved.IsSuccess)
                {
                    return Result<bool>.Failure(resolved.Error!);
                }

                var nic = resolved.Value!;
                return await _capture
                    .AddCaptureInterfaceAsync(sessionId, new InterfaceSelector(nic.Id, nic.Name), token)
                    .ConfigureAwait(false);
            },
            ct);
}

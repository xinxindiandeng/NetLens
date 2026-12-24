namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;

/// <summary>用例：查询 / 确认 / 撤回微信与小程序合规授权（未确认前不读取、不解包任何包）。</summary>
public sealed class ManageWeChatConsentUseCase
{
    private readonly UseCaseRunner _runner;
    private readonly IWeChatComplianceGate _gate;

    /// <summary>构造用例。</summary>
    /// <param name="runner">用例执行器。</param>
    /// <param name="gate">合规门禁。</param>
    public ManageWeChatConsentUseCase(UseCaseRunner runner, IWeChatComplianceGate gate)
    {
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(gate);
        _runner = runner;
        _gate = gate;
    }

    /// <summary>查询当前是否已确认授权。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<WeChatConsentDto>> GetStatusAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-consent-status",
            _ => Task.FromResult(Result<WeChatConsentDto>.Success(new WeChatConsentDto(_gate.IsAccepted))),
            ct);

    /// <summary>确认授权（仅处理本人设备/账号或已获授权目标）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<WeChatConsentDto>> AcceptAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-consent-accept",
            async token =>
            {
                await _gate.AcceptAsync(token).ConfigureAwait(false);
                return Result<WeChatConsentDto>.Success(new WeChatConsentDto(_gate.IsAccepted));
            },
            ct);

    /// <summary>撤回授权（立即不再读取或展示任何包数据）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<WeChatConsentDto>> RevokeAsync(CancellationToken ct) =>
        _runner.RunAsync(
            "wechat-consent-revoke",
            async token =>
            {
                await _gate.RevokeAsync(token).ConfigureAwait(false);
                return Result<WeChatConsentDto>.Success(new WeChatConsentDto(_gate.IsAccepted));
            },
            ct);
}

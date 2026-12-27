namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Ai;

/// <summary>AI 解释包命令（§附录 A / F86）：包 Id + 是否只走离线摘要。</summary>
/// <param name="PacketId">包 Id（必须大于 0，校验归服务）。</param>
/// <param name="OfflineOnly">只产出确定性离线摘要，不请求模型。</param>
public sealed record AiExplainPacketCommand(long PacketId, bool OfflineOnly = false);

/// <summary>
/// AI 辅助用例（补齐审计 §23 遗留项 `AiAssistUseCase`）：把 <see cref="AiService"/> 的解释包与过滤建议
/// 收进应用层，统一走 <see cref="UseCaseRunner"/> 的结果日志与异常分类（校验 / 未找到 / 不支持仍由服务抛出后转失败结果）。
/// 本用例不发起流式问答、不调用写工具（那两条各有既有入口）。
/// </summary>
public sealed class AiAssistUseCase
{
    private readonly AiService _ai;
    private readonly UseCaseRunner _runner;

    /// <summary>构造 AI 辅助用例。</summary>
    /// <param name="ai">AI 服务。</param>
    /// <param name="runner">用例执行器。</param>
    public AiAssistUseCase(AiService ai, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(ai);
        ArgumentNullException.ThrowIfNull(runner);
        _ai = ai;
        _runner = runner;
    }

    /// <summary>解释一个包（离线摘要或模型解释）。</summary>
    /// <param name="command">解释命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PacketExplanation>> ExplainPacketAsync(AiExplainPacketCommand command, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "ai-explain-packet",
            async token =>
            {
                var explanation = await _ai
                    .ExplainPacketAsync(command.PacketId, new AiRunOptions(OfflineOnly: command.OfflineOnly), token)
                    .ConfigureAwait(false);
                return Result<PacketExplanation>.Success(explanation);
            },
            ct);
    }

    /// <summary>把自然语言筛选需求转成显示过滤器建议。</summary>
    /// <param name="naturalLanguage">自然语言筛选需求。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<FilterSuggestion>> SuggestFilterAsync(string naturalLanguage, CancellationToken ct = default) =>
        _runner.RunAsync(
            "ai-suggest-filter",
            async token => Result<FilterSuggestion>.Success(await _ai.GenerateFilterAsync(naturalLanguage, token).ConfigureAwait(false)),
            ct);
}

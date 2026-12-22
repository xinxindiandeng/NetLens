namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>改包规划/校验/预览/执行统一入口（实现位于 <c>Modules.Rules</c>）。</summary>
public interface IModificationEngine
{
    /// <summary>根据请求构建不可变改包计划。</summary>
    /// <param name="request">规划请求。</param>
    /// <param name="dissected">解析树（语义目标定位用，可空）。</param>
    /// <param name="raw">原始帧（可空）。</param>
    ModificationPlan BuildPlan(ModificationPlanRequest request, DissectedPacket? dissected, RawPacketView? raw);

    /// <summary>校验改包计划并产出干跑预览。</summary>
    /// <param name="plan">改包计划。</param>
    /// <param name="source">原始帧（可空）。</param>
    ModificationValidation Validate(ModificationPlan plan, RawPacketView? source);

    /// <summary>干跑预览改包结果。</summary>
    /// <param name="plan">改包计划。</param>
    /// <param name="source">原始帧（可空）。</param>
    ModificationPreview Preview(ModificationPlan plan, RawPacketView? source);

    /// <summary>按通道执行已验证的改包计划。</summary>
    /// <param name="plan">改包计划。</param>
    /// <param name="validation">校验结果。</param>
    /// <param name="ctx">执行上下文。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<ModificationExecutionResult> ExecuteAsync(
        ModificationPlan plan,
        ModificationValidation validation,
        ModificationApplyContext ctx,
        CancellationToken ct);
}

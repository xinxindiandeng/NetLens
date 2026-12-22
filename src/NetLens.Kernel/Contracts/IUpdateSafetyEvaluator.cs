namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>环境安全门禁（主文档 §3.8.2 / §19.5）。</summary>
public interface IUpdateSafetyEvaluator
{
    /// <summary>评估计划在当前环境下的阻塞/告警项。</summary>
    /// <param name="plan">更新计划。</param>
    /// <param name="env">环境快照。</param>
    /// <param name="settings">更新设置。</param>
    IReadOnlyList<UpdateBlocker> Evaluate(UpdatePlan plan, UpdateEnvironmentSnapshot env, UpdateSettings settings);
}

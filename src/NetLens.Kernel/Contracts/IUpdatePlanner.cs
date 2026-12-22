namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>生成更新计划（纯计算；主文档 §3.8.2）。</summary>
public interface IUpdatePlanner
{
    /// <summary>创建更新计划。</summary>
    /// <param name="release">目标发布。</param>
    /// <param name="env">环境快照。</param>
    /// <param name="settings">更新设置。</param>
    /// <param name="options">应用选项。</param>
    UpdatePlan CreatePlan(ReleaseInfo release, UpdateEnvironmentSnapshot env, UpdateSettings settings, UpdateApplyOptions options);

    /// <summary>环境变化后重新计算计划。</summary>
    /// <param name="plan">原计划。</param>
    /// <param name="env">最新环境快照。</param>
    UpdatePlan Replan(UpdatePlan plan, UpdateEnvironmentSnapshot env);
}

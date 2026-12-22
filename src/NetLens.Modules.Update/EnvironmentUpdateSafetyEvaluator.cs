namespace NetLens.Modules.Update;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>更新安全门禁最小实现（主文档 §19.5）：按环境活动状态与磁盘余量返回阻塞/告警项。</summary>
public sealed class EnvironmentUpdateSafetyEvaluator : IUpdateSafetyEvaluator
{
    /// <inheritdoc />
    public IReadOnlyList<UpdateBlocker> Evaluate(UpdatePlan plan, UpdateEnvironmentSnapshot env, UpdateSettings settings)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(env);
        ArgumentNullException.ThrowIfNull(settings);
        var blockers = new List<UpdateBlocker>();
        var overwriteLike = plan.Mode is UpdateApplyMode.Overwrite or UpdateApplyMode.RestartRequired || plan.RequiresRestart;
        if (overwriteLike)
        {
            if (env.IsCapturing)
            {
                blockers.Add(new UpdateBlocker("update.capture_active", UpdateBlockerSeverity.Blocker, "抓包进行中，禁止覆盖安装/重启更新。"));
            }

            if (env.IsProxyRunning)
            {
                blockers.Add(new UpdateBlocker("update.proxy_active", UpdateBlockerSeverity.Blocker, "代理服务运行中，禁止覆盖安装/重启更新。"));
            }

            if (env.HasPausedBreakpoints)
            {
                blockers.Add(new UpdateBlocker("update.breakpoint_paused", UpdateBlockerSeverity.Blocker, "存在暂停中的断点，禁止覆盖安装/重启更新。"));
            }

            if (env.HasPendingIntercepts)
            {
                blockers.Add(new UpdateBlocker("update.intercept_pending", UpdateBlockerSeverity.Blocker, "存在待处理的拦截，禁止覆盖安装/重启更新。"));
            }

            if (env.ActiveExports > 0)
            {
                blockers.Add(new UpdateBlocker("update.export_active", UpdateBlockerSeverity.Blocker, "导出任务进行中，禁止覆盖安装/重启更新。"));
            }
        }
        else if (env.HasPausedBreakpoints)
        {
            blockers.Add(new UpdateBlocker("update.hotswap_breakpoint_active", UpdateBlockerSeverity.Warning, "断点暂停中，热插拔可能影响在途事务。"));
        }
        else if (env.ActiveSessions > 0)
        {
            blockers.Add(new UpdateBlocker("update.hotswap_sessions_active", UpdateBlockerSeverity.Warning, $"存在 {env.ActiveSessions} 个活动会话，热插拔前需确认排空。"));
        }

        if (env.FreeDiskBytes < plan.RequiredDiskBytes)
        {
            blockers.Add(new UpdateBlocker("update.disk_insufficient", UpdateBlockerSeverity.Blocker, $"磁盘空间不足：需要 {plan.RequiredDiskBytes} 字节，可用 {env.FreeDiskBytes} 字节。"));
        }

        if (env.IsMeteredNetwork && !settings.UseMeteredNetwork)
        {
            blockers.Add(new UpdateBlocker("update.metered_network", UpdateBlockerSeverity.Warning, "当前为计量网络：已按设置避免检查/下载。"));
        }

        return blockers;
    }
}

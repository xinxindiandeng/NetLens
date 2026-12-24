namespace NetLens.Application.Mapping;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Services.Applications;

/// <summary>应用抓包领域模型 → DTO 的集中映射（服务与用例共用，保持字段口径一致）。</summary>
internal static class AppCaptureMapper
{
    /// <summary>映射应用候选（多开实例明细 + 发布者 / 窗口 / 提升态）。</summary>
    public static AppCandidateDto ToDto(AppCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var instances = new List<AppCandidateInstanceDto>(candidate.Instances.Count);
        foreach (var instance in candidate.Instances)
        {
            instances.Add(new AppCandidateInstanceDto(instance.Pid, instance.Name, instance.Path, instance.HasWindow, instance.IsElevated));
        }

        return new AppCandidateDto(
            candidate.AppId,
            candidate.Name,
            candidate.Path,
            instances,
            candidate.Publisher,
            candidate.HasWindow,
            candidate.IsElevated);
    }

    /// <summary>映射应用抓包汇总（应用汇总 + 归属统计 + 提示）。</summary>
    public static AppCaptureSummaryDto ToDto(AppCaptureSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        var apps = new List<AppCaptureAppSummaryDto>(summary.Apps.Count);
        foreach (var app in summary.Apps)
        {
            var instances = new List<AppCaptureInstanceSummaryDto>(app.Instances.Count);
            foreach (var instance in app.Instances)
            {
                instances.Add(new AppCaptureInstanceSummaryDto(instance.Pid, instance.PacketCount, instance.ByteCount));
            }

            apps.Add(new AppCaptureAppSummaryDto(
                app.AppId,
                app.Name,
                app.Path,
                app.Pids,
                app.PacketCount,
                app.ByteCount,
                app.FlowCount,
                app.HighConfidencePackets,
                app.InferredConfidencePackets,
                instances));
        }

        var stats = summary.Stats;
        var statsDto = new AttributionStatsDto(
            stats.PacketCount,
            stats.AttributedPackets,
            stats.UnattributedPackets,
            stats.HighConfidencePackets,
            stats.InferredConfidencePackets,
            stats.UnattributedRatio);
        return new AppCaptureSummaryDto(summary.SessionId, apps, statsDto, summary.Warnings);
    }

    /// <summary>映射单个应用抓包目标（含固定实例标记）。</summary>
    public static AppTargetDto ToDto(AppCaptureTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return new AppTargetDto(
            target.AppId,
            target.Name,
            target.Path,
            target.Pid,
            target.StartTimeUtcTicks,
            target.Label,
            target.IsPinned);
    }

    /// <summary>映射不可变应用抓包范围（目标 + 排除项 + 子进程开关）。</summary>
    public static CaptureScopeDto ToDto(AppCaptureScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var targets = new List<AppTargetDto>(scope.Targets.Count);
        foreach (var target in scope.Targets)
        {
            targets.Add(ToDto(target));
        }

        var excludes = new List<AppTargetDto>(scope.Excludes?.Count ?? 0);
        if (scope.Excludes is { Count: > 0 } sourceExcludes)
        {
            foreach (var exclude in sourceExcludes)
            {
                excludes.Add(ToDto(exclude));
            }
        }

        return new CaptureScopeDto(targets, excludes, scope.IncludeChildren);
    }

    /// <summary>映射会话中目标热更新结果。</summary>
    public static CaptureScopeUpdateDto ToDto(AppCaptureScopeUpdate update)
    {
        ArgumentNullException.ThrowIfNull(update);
        return new CaptureScopeUpdateDto(update.SessionId, ToDto(update.Scope), update.UpdatedAtUtc);
    }

    /// <summary>映射归属诊断结果（诊断快照 + 流归属表快照）。</summary>
    public static AttributionDiagnosticsReportDto ToDto(AppAttributionDiagnostics diagnostics)
    {
        ArgumentNullException.ThrowIfNull(diagnostics);
        var topFlows = new List<FlowOwnerRowDto>(diagnostics.TopFlows?.Count ?? 0);
        if (diagnostics.TopFlows is { Count: > 0 } snapshots)
        {
            foreach (var snapshot in snapshots)
            {
                topFlows.Add(ToDto(snapshot));
            }
        }

        var dto = new AttributionDiagnosticsDto(
            diagnostics.Platform,
            diagnostics.CapturePath,
            diagnostics.WinDivertAvailable,
            diagnostics.WinDivertFlowAvailable,
            diagnostics.NpcapAvailable,
            diagnostics.EtwAvailable,
            diagnostics.FlowFilterMode,
            diagnostics.FlowTableSize,
            diagnostics.UnknownRate,
            diagnostics.DroppedByScope,
            diagnostics.PendingOverflows,
            diagnostics.Hints,
            diagnostics.DroppedUnresolved,
            diagnostics.EtwFallback,
            diagnostics.KeptPackets,
            diagnostics.IsCapturing,
            diagnostics.SessionId,
            diagnostics.ConnectionTableAvailable,
            diagnostics.CatalogAvailable);
        return new AttributionDiagnosticsReportDto(dto, topFlows);
    }

    /// <summary>映射单条流归属快照（流键转展示文本；来源/置信度保留枚举名）。</summary>
    public static FlowOwnerRowDto ToDto(FlowOwnerSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return new FlowOwnerRowDto(
            snapshot.Key.ToString(),
            snapshot.ProcessId,
            snapshot.InstanceKey,
            snapshot.Source.ToString(),
            snapshot.Confidence.ToString(),
            snapshot.UpdatedAt);
    }
}

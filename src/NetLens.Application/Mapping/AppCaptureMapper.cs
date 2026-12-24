namespace NetLens.Application.Mapping;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;

/// <summary>应用抓包领域模型 → DTO 的集中映射（服务与用例共用，保持字段口径一致）。</summary>
internal static class AppCaptureMapper
{
    /// <summary>映射应用候选（多开实例明细）。</summary>
    public static AppCandidateDto ToDto(AppCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var instances = new List<AppCandidateInstanceDto>(candidate.Instances.Count);
        foreach (var instance in candidate.Instances)
        {
            instances.Add(new AppCandidateInstanceDto(instance.Pid, instance.Name, instance.Path));
        }

        return new AppCandidateDto(candidate.AppId, candidate.Name, candidate.Path, instances);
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
}

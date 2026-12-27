namespace NetLens.Services.Analysis;

using NetLens.Kernel.Models;

/// <summary>分析剧本（F107）：决定离线规则保留的类型子集、是否调用 LLM、提示词关注点与洞察上限。</summary>
/// <param name="Id">剧本 Id（请求可显式指定，大小写不敏感）。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Kinds">保留的洞察类型（空表示不限）。</param>
/// <param name="Focus">提示词关注点。</param>
/// <param name="IncludeOverview">是否产出「范围概览」洞察。</param>
/// <param name="AllowLlm">是否允许追加 LLM 综合。</param>
/// <param name="MaxInsights">剧本级洞察上限（与请求的 <see cref="AnalysisRequest.MaxInsights"/> 取小）。</param>
public sealed record AnalysisPlaybook(
    string Id,
    string DisplayName,
    IReadOnlyList<AnalysisKind> Kinds,
    string Focus,
    bool IncludeOverview = true,
    bool AllowLlm = true,
    int MaxInsights = 12);

/// <summary>
/// 内置剧本目录（M13 / F107）：按 Id 精确匹配（忽略大小写），未命中按分析类型回落，最后退「综合体检」。
/// 纯静态表，不读配置、不联网；未知 Id 不报错，只回落（请求校验交给调用方）。
/// </summary>
public static class AnalysisPlaybookCatalog
{
    /// <summary>内置剧本（顺序即回落优先级）。</summary>
    public static IReadOnlyList<AnalysisPlaybook> All { get; } =
    [
        new("general", "综合体检", [], "整体健康度：握手、错误码、重传与流量结构"),
        new("root-cause", "根因定位", [AnalysisKind.RootCause, AnalysisKind.Anomaly, AnalysisKind.ProtocolError, AnalysisKind.Performance], "从错误码与异常专家逆推唯一根因，给出可验证的下一步", MaxInsights: 8),
        new("performance", "性能诊断", [AnalysisKind.Performance], "重传、乱序、零窗口、RTT 尖峰与吞吐瓶颈", MaxInsights: 8),
        new("security", "安全暴露", [AnalysisKind.Security], "明文凭据、异常端口、可疑上下行与证书问题", IncludeOverview: false, MaxInsights: 8),
        new("protocol-error", "协议错误", [AnalysisKind.ProtocolError], "畸形报文、校验失败与状态码异常", MaxInsights: 8),
    ];

    /// <summary>按 Id 取剧本（忽略大小写与首尾空白）。</summary>
    /// <param name="id">剧本 Id（可空）。</param>
    /// <param name="playbook">命中的剧本。</param>
    public static bool TryGet(string? id, out AnalysisPlaybook playbook)
    {
        var found = string.IsNullOrWhiteSpace(id)
            ? null
            : All.FirstOrDefault(item => string.Equals(item.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
        playbook = found!;
        return found is not null;
    }

    /// <summary>解析请求对应剧本：显式 Id 优先 → 按类型匹配 → 「综合体检」。</summary>
    /// <param name="request">分析请求。</param>
    public static AnalysisPlaybook Resolve(AnalysisRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (TryGet(request.PlaybookId, out var explicitPlaybook))
        {
            return explicitPlaybook;
        }

        return All.FirstOrDefault(item => item.Kinds.Contains(request.Kind)) ?? All[0];
    }
}

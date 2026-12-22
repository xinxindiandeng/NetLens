namespace NetLens.Kernel.Models;

/// <summary>规则生效阶段。</summary>
public enum RulePhase
{
    /// <summary>请求阶段（应用平面）。</summary>
    Request,

    /// <summary>响应阶段（应用平面）。</summary>
    Response,

    /// <summary>原始包阶段（原始包平面）。</summary>
    Packet,

    /// <summary>两阶段均生效（应用平面为请求+响应，原始包平面为双向包）。</summary>
    Both,
}

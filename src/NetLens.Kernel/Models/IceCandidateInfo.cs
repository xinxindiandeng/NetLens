namespace NetLens.Kernel.Models;

/// <summary>ICE 候选/路径摘要（主文档 §3.6.4）。</summary>
/// <param name="Ufrag">用户名片段（可空）。</param>
/// <param name="Pwd">密码（可空；展示时应脱敏）。</param>
/// <param name="Foundation">候选 foundation。</param>
/// <param name="Transport">传输协议（<c>udp</c>/<c>tcp</c>）。</param>
/// <param name="Address">候选地址（可空）。</param>
/// <param name="Port">候选端口（可空）。</param>
/// <param name="CandidateType">候选类型（<c>host</c>/<c>srflx</c>/<c>prflx</c>/<c>relay</c>）。</param>
/// <param name="Priority">优先级。</param>
/// <param name="Selected">是否为选中的候选对。</param>
/// <param name="TurnServerFlowId">关联 TURN 服务器流 ID（可空）。</param>
public sealed record IceCandidateInfo(
    string? Ufrag,
    string? Pwd,
    string Foundation,
    string Transport,
    string? Address,
    int? Port,
    string CandidateType,
    int Priority,
    bool Selected,
    long? TurnServerFlowId = null);

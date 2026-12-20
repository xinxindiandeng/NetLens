namespace NetLens.Services.Toolbox;

/// <summary>协议工具箱的工具声明（只描述元数据；具体执行见 <see cref="ProtocolToolbox"/>）。</summary>
/// <param name="Id">工具标识（与原型 <c>PROTO_TOOLSETS</c> 对齐）。</param>
/// <param name="Family">协议族分组（link/ip/tcpudp/dns/tls/http/ws/quic/rpc/custom）。</param>
/// <param name="Name">展示名称。</param>
/// <param name="Hint">输入提示。</param>
/// <param name="Implemented">是否已有本地实现；<c>false</c> 表示界面标注「规划中」且不可执行。</param>
public sealed record ProtocolToolDefinition(
    string Id,
    string Family,
    string Name,
    string Hint,
    bool Implemented);

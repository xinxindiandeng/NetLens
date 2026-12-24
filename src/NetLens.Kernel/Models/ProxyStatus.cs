namespace NetLens.Kernel.Models;

/// <summary>代理运行状态快照（只读投影，不含凭据）。</summary>
/// <param name="State">当前运行状态。</param>
/// <param name="Running">是否正在监听。</param>
/// <param name="ListenAddress">实际监听地址。</param>
/// <param name="Port">实际监听端口（端口为 0 启动后为系统分配的端口）。</param>
/// <param name="ActiveConnections">当前活动连接数。</param>
/// <param name="AcceptedConnections">累计接受连接数。</param>
/// <param name="RejectedConnections">因连接上限或校验失败拒绝的连接数。</param>
/// <param name="TlsInterceptionEnabled">是否真正启用了 HTTPS 解密（未配置证书颁发机构或配置关闭时为 <c>false</c>）。</param>
/// <param name="StartedAt">本次启动时间（未运行为 <c>null</c>）。</param>
/// <param name="Warning">能力降级说明（如仅透传不解密）。</param>
/// <param name="Recording">明文落库摘要（未接入记录器或尚未收尾为 <c>null</c>）。</param>
public sealed record ProxyStatus(
    ProxyState State,
    bool Running,
    string ListenAddress,
    int Port,
    int ActiveConnections,
    long AcceptedConnections,
    long RejectedConnections,
    bool TlsInterceptionEnabled,
    DateTimeOffset? StartedAt,
    string? Warning = null,
    ProxyRecordingSummary? Recording = null);

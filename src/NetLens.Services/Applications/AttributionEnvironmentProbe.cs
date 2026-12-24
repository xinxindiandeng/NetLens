namespace NetLens.Services.Applications;

using NetLens.Kernel.Contracts;
using NetLens.Modules.Capture;

/// <summary>
/// 归属诊断的环境探测（只读）：把“抓包源 / ETW / 系统连接表 / 应用目录”是否可用收敛为可替换依赖，
/// 便于测试注入可用性组合、并让诊断结果给出可操作建议（安装 / 提权 / 切换路径）。
/// 所有探测方法只检查能力，不打开抓包句柄、不启动 ETW 会话、不抛异常。
/// </summary>
public interface IAttributionEnvironmentProbe
{
    /// <summary>实时抓包源（Npcap / wpcap.dll）是否可用。</summary>
    /// <param name="reason">不可用原因（可用时为 <c>null</c>）。</param>
    bool IsNpcapAvailable(out string? reason);

    /// <summary>ETW 短连接归属兜底是否可用（需 Windows + 管理员 + 64 位）。</summary>
    /// <param name="reason">不可用原因（可用时为 <c>null</c>）。</param>
    bool IsEtwAvailable(out string? reason);

    /// <summary>系统 TCP/UDP 连接表（用户态归属 High）是否可用。</summary>
    /// <param name="reason">不可用原因（可用时为 <c>null</c>）。</param>
    bool IsConnectionTableAvailable(out string? reason);

    /// <summary>应用目录（运行中进程枚举）是否可用。</summary>
    /// <param name="reason">不可用原因（可用时为 <c>null</c>）。</param>
    bool IsCatalogAvailable(out string? reason);
}

/// <summary>
/// 默认环境探测：Npcap 经 <see cref="PcapCaptureSourceFactory.IsAvailable"/>，ETW 经宿主注入的
/// <see cref="IEtwNetworkOwnerSource"/>，连接表与应用目录分别经对应契约探测；未注入的依赖按不可用处理并给出原因。
/// </summary>
public sealed class DefaultAttributionEnvironmentProbe : IAttributionEnvironmentProbe
{
    private readonly ApplicationCatalogService _catalog;
    private readonly IConnectionOwnerProvider? _owners;
    private readonly IEtwNetworkOwnerSource? _etw;

    /// <summary>构造默认环境探测。</summary>
    /// <param name="catalog">应用目录服务（进程枚举与可用性探测）。</param>
    /// <param name="owners">系统连接表读取器（可空；为空时连接表按不可用处理）。</param>
    /// <param name="etw">ETW 归属事件源（可空；为空时 ETW 按不可用处理）。</param>
    public DefaultAttributionEnvironmentProbe(
        ApplicationCatalogService catalog,
        IConnectionOwnerProvider? owners = null,
        IEtwNetworkOwnerSource? etw = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        _catalog = catalog;
        _owners = owners;
        _etw = etw;
    }

    /// <inheritdoc />
    public bool IsNpcapAvailable(out string? reason) => new PcapCaptureSourceFactory().IsAvailable(out reason);

    /// <inheritdoc />
    public bool IsEtwAvailable(out string? reason)
    {
        if (_etw is null)
        {
            reason = "未配置 ETW 归属事件源（宿主未注入 IEtwNetworkOwnerSource）。";
            return false;
        }

        return _etw.IsAvailable(out reason);
    }

    /// <inheritdoc />
    public bool IsConnectionTableAvailable(out string? reason)
    {
        if (_owners is null)
        {
            reason = "未配置系统连接表读取器（宿主未注入 IConnectionOwnerProvider）。";
            return false;
        }

        return _owners.IsAvailable(out reason);
    }

    /// <inheritdoc />
    public bool IsCatalogAvailable(out string? reason) => _catalog.IsAvailable(out reason);
}

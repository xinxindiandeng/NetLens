namespace NetLens.Kernel.Models;

/// <summary>可供抓包的网络接口摘要（进程外/驱动差异由模块层消化，服务与 UI 只读该模型）。</summary>
/// <param name="Id">源内部标识（Windows Npcap 为 <c>\Device\NPF_{GUID}</c>，供打开抓包源时原样传入）。</param>
/// <param name="Name">面向用户的接口名称（优先系统描述，缺失时回退设备路径）。</param>
/// <param name="Description">原始描述文本（可能为空）。</param>
/// <param name="IsLoopback">是否为环回适配器。</param>
/// <param name="IsUp">接口是否处于启用（Up）状态。</param>
/// <param name="Addresses">接口地址文本列表（IPv4/IPv6，已排除空地址）。</param>
public sealed record NetworkInterfaceInfo(
    string Id,
    string Name,
    string? Description = null,
    bool IsLoopback = false,
    bool IsUp = true,
    IReadOnlyList<string>? Addresses = null)
{
    /// <summary>地址列表的非空视图（无地址时返回空数组，避免调用方判空）。</summary>
    public IReadOnlyList<string> SafeAddresses => Addresses ?? Array.Empty<string>();
}

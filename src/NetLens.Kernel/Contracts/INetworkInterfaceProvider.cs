namespace NetLens.Kernel.Contracts;

using System.Net;
using NetLens.Kernel.Models;

/// <summary>网络接口枚举契约：由平台/抓包模块实现，服务与应用只依赖本契约。</summary>
/// <remarks>
/// 默认实现约定 <see cref="IsAvailable"/> 为可用；驱动/权限缺失的实现应覆盖它并返回原因，
/// 避免把“为什么看不到网卡”的诊断逻辑散落到界面或命令行。
/// </remarks>
public interface INetworkInterfaceProvider
{
    /// <summary>返回当前可见的网络接口（顺序稳定，供序号选择使用；不可用时返回空列表）。</summary>
    IReadOnlyList<NetworkInterfaceInfo> GetInterfaces();

    /// <summary>返回指定接口的本地地址列表（接口不存在时返回空列表）。</summary>
    IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId);

    /// <summary>自动探测首选抓包接口：优先已启用、非环回且带非链路本地 IPv4 的接口；找不到返回 <c>null</c>。</summary>
    string? DetectPrimaryInterface();

    /// <summary>枚举能力是否可用；不可用时给出面向用户的原因（驱动缺失、平台不支持等）。</summary>
    bool IsAvailable(out string? reason)
    {
        reason = null;
        return true;
    }
}

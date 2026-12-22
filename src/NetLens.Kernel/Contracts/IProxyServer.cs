namespace NetLens.Kernel.Contracts;

using System.Net;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>代理服务器契约：监听/连接管理/状态快照；失败以 <see cref="NetLensException"/> 或错误事件表达。</summary>
public interface IProxyServer
{
    /// <summary>当前/最近一次启动使用的配置（未启动时为空默认实例）。</summary>
    ProxyOptions Options { get; }

    /// <summary>当前运行状态。</summary>
    ProxyState State { get; }

    /// <summary>当前状态快照（线程安全）。</summary>
    ProxyStatus Snapshot();

    /// <summary>按配置启动监听（端口 0 由系统分配）；已运行时返回验证错误。</summary>
    /// <param name="options">代理配置。</param>
    /// <param name="ct">取消令牌。</param>
    Task StartAsync(ProxyOptions options, CancellationToken ct);

    /// <summary>停止监听并等待活动连接收尾；未运行时为空操作。</summary>
    /// <param name="ct">取消令牌。</param>
    Task StopAsync(CancellationToken ct);

    /// <summary>接受了一个客户端连接。</summary>
    event Action<IPEndPoint>? ClientConnected;

    /// <summary>代理内部错误事件（连接断开 / 上游失败 / 协议错误；不携带载荷）。</summary>
    event Action<string>? Error;
}

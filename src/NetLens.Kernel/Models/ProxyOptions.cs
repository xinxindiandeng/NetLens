namespace NetLens.Kernel.Models;

/// <summary>代理服务器配置（不可变；由 <c>ProxyService.StartAsync</c> 传入）。</summary>
public sealed record ProxyOptions
{
    /// <summary>监听地址（默认仅本机回环；设为 <c>0.0.0.0</c> 可接受局域网设备代理）。</summary>
    public string ListenAddress { get; init; } = "127.0.0.1";

    /// <summary>监听端口（<c>0</c> 表示由系统分配临时端口；默认 8888）。</summary>
    public int Port { get; init; } = 8888;

    /// <summary>启用的代理协议。</summary>
    public ProxyProtocols Protocols { get; init; } = ProxyProtocols.Http;

    /// <summary>是否请求 HTTPS 解密（当前最小模块仅支持 CONNECT 透传，状态中会给出未解密提示）。</summary>
    public bool EnableHttpsInterception { get; init; } = true;

    /// <summary>最大并发连接数。</summary>
    public int MaxConnections { get; init; } = 2048;

    /// <summary>连接上游超时（默认 15 秒）。</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>连接空闲超时（默认 120 秒）。</summary>
    public TimeSpan IdleTimeout { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>不经代理直连的主机模式（<c>*</c> 通配）。</summary>
    public IReadOnlyList<string> BypassHosts { get; init; } = [];

    /// <summary>仅对这些主机启用 HTTPS 解密（空表示全部）。</summary>
    public IReadOnlyList<string> InterceptHosts { get; init; } = [];

    /// <summary>回环地址是否绕过代理。</summary>
    public bool EnableLoopbackBypass { get; init; } = true;
}

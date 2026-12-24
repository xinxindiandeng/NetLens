namespace NetLens.Kernel.Models;

/// <summary>代理支持的入口协议集合（按位组合）。</summary>
[Flags]
public enum ProxyProtocols
{
    /// <summary>未启用任何协议。</summary>
    None = 0,

    /// <summary>HTTP 正向代理（含 CONNECT 隧道）。</summary>
    Http = 1,

    /// <summary>SOCKS5 代理（无认证 + CONNECT）。</summary>
    Socks5 = 2,
}

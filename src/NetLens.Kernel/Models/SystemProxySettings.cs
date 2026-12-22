namespace NetLens.Kernel.Models;

/// <summary>要写入系统的代理设置。</summary>
/// <param name="Host">代理主机。</param>
/// <param name="Port">代理端口。</param>
/// <param name="BypassList">绕过列表（分号分隔的主机模式，可空）。</param>
/// <param name="BypassLocal">是否绕过本地地址。</param>
public sealed record SystemProxySettings(
    string Host,
    int Port,
    string? BypassList = null,
    bool BypassLocal = true);

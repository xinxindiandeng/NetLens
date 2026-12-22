namespace NetLens.Kernel.Models;

/// <summary>当前系统代理状态（只读）。</summary>
/// <param name="Enabled">系统代理是否启用。</param>
/// <param name="Host">代理主机（未启用时可能为 <c>null</c>）。</param>
/// <param name="Port">代理端口（未启用时可能为 <c>null</c>）。</param>
/// <param name="BypassList">绕过列表（可空）。</param>
public sealed record SystemProxyState(
    bool Enabled,
    string? Host = null,
    int? Port = null,
    string? BypassList = null);

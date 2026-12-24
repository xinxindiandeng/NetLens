namespace NetLens.Modules.Proxy;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 非 Windows 平台的系统代理回退实现（Windows 走 <see cref="WindowsSystemProxy"/>）：
/// 三个操作均返回结构化 <see cref="ErrorKind.Unsupported"/> 异常，不伪造已修改系统设置。
/// </summary>
public sealed class UnsupportedSystemProxy : ISystemProxy
{
    private static NetLensException Unsupported() => new(new ErrorInfo(
        ErrorKind.Unsupported,
        "proxy.system_proxy_unsupported",
        "系统代理设置尚未实现：需 M14 Platform 模块（Windows WinINET/WinHTTP 注册表写入）。",
        "请手动把系统代理指向 127.0.0.1:<代理端口>，或等待 Platform 模块接入。"));

    /// <inheritdoc />
    public Task<SystemProxyState> GetStateAsync(CancellationToken ct) => throw Unsupported();

    /// <inheritdoc />
    public Task<SystemProxySnapshot> EnableAsync(SystemProxySettings settings, CancellationToken ct) => throw Unsupported();

    /// <inheritdoc />
    public Task RestoreAsync(SystemProxySnapshot snapshot, CancellationToken ct) => throw Unsupported();
}

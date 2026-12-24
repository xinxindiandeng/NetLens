namespace NetLens.Modules.Proxy;

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// Windows 系统代理实现（M14 能力落在代理模块内的一处实现）：写 <c>HKCU\...\Internet Settings</c> 的
/// <c>ProxyEnable</c>/<c>ProxyServer</c>/<c>ProxyOverride</c>，并调用 WinINET <c>InternetSetOption</c> 让设置立即生效。
/// 启用时记录注册表原值，<see cref="RestoreAsync"/> 原样写回；非 Windows 平台返回结构化
/// <see cref="ErrorKind.Unsupported"/>，不伪造已修改系统设置。
/// </summary>
public sealed class WindowsSystemProxy : ISystemProxy
{
    private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    private const string ProxyEnableName = "ProxyEnable";
    private const string ProxyServerName = "ProxyServer";
    private const string ProxyOverrideName = "ProxyOverride";
    private const int InternetOptionRefresh = 37;
    private const int InternetOptionSettingsChanged = 39;

    private readonly object _gate = new();
    private PreviousRaw? _previousRaw;

    /// <inheritdoc />
    public Task<SystemProxyState> GetStateAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            throw Unsupported();
        }

        using var key = Registry.CurrentUser.OpenSubKey(KeyPath, writable: false);
        var enabled = (key?.GetValue(ProxyEnableName) as int? ?? 0) != 0;
        var server = key?.GetValue(ProxyServerName) as string;
        var proxyOverride = key?.GetValue(ProxyOverrideName) as string;
        WinInetProxyValue.TryParseServer(server, proxyOverride, out var settings);
        return Task.FromResult(settings is null || !enabled
            ? new SystemProxyState(false, BypassList: proxyOverride)
            : new SystemProxyState(true, settings.Host, settings.Port, settings.BypassList));
    }

    /// <inheritdoc />
    public Task<SystemProxySnapshot> EnableAsync(SystemProxySettings settings, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            throw Unsupported();
        }

        if (string.IsNullOrWhiteSpace(settings.Host))
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.system_proxy_invalid_host",
                "系统代理主机不能为空。"));
        }

        if (settings.Port is <= 0 or > 65535)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "proxy.system_proxy_invalid_port",
                $"系统代理端口非法：{settings.Port}（应在 1–65535）。"));
        }

        lock (_gate)
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath)
                ?? throw new NetLensException(new ErrorInfo(
                    ErrorKind.Permission,
                    "proxy.system_proxy_denied",
                    "无法打开系统代理注册表项。",
                    "请以当前用户身份重新运行，或手动设置系统代理。"));
            var rawEnable = key.GetValue(ProxyEnableName) as int? ?? 0;
            var rawServer = key.GetValue(ProxyServerName) as string;
            var rawOverride = key.GetValue(ProxyOverrideName) as string;
            _previousRaw = new PreviousRaw(rawEnable, rawServer, rawOverride);

            key.SetValue(ProxyEnableName, 1, RegistryValueKind.DWord);
            key.SetValue(ProxyServerName, WinInetProxyValue.FormatServer(settings.Host.Trim(), settings.Port), RegistryValueKind.String);
            WriteOrDelete(key, ProxyOverrideName, WinInetProxyValue.FormatOverride(settings));
            NotifyChanged();

            WinInetProxyValue.TryParseServer(rawServer, rawOverride, out var previous);
            return Task.FromResult(new SystemProxySnapshot(previous, rawEnable != 0, DateTimeOffset.UtcNow));
        }
    }

    /// <inheritdoc />
    public Task RestoreAsync(SystemProxySnapshot snapshot, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ct.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            throw Unsupported();
        }

        lock (_gate)
        {
            using var key = Registry.CurrentUser.CreateSubKey(KeyPath)
                ?? throw new NetLensException(new ErrorInfo(
                    ErrorKind.Permission,
                    "proxy.system_proxy_denied",
                    "无法打开系统代理注册表项。",
                    "请手动还原系统代理设置。"));
            var raw = _previousRaw;
            _previousRaw = null;

            if (raw is { } previous)
            {
                key.SetValue(ProxyEnableName, previous.Enable, RegistryValueKind.DWord);
                WriteOrDelete(key, ProxyServerName, previous.Server);
                WriteOrDelete(key, ProxyOverrideName, previous.Override);
            }
            else if (snapshot is { WasEnabled: true, Previous: not null })
            {
                // ponytail: 跨进程恢复时快照只保留归一后的 host/port/bypass，无法还原 per-protocol 原串；
                // 同进程（启用与恢复同一实例）走上面的注册表原值路径，保真。
                key.SetValue(ProxyEnableName, 1, RegistryValueKind.DWord);
                key.SetValue(
                    ProxyServerName,
                    WinInetProxyValue.FormatServer(snapshot.Previous.Host, snapshot.Previous.Port),
                    RegistryValueKind.String);
                WriteOrDelete(key, ProxyOverrideName, WinInetProxyValue.FormatOverride(snapshot.Previous));
            }
            else
            {
                key.SetValue(ProxyEnableName, 0, RegistryValueKind.DWord);
            }

            NotifyChanged();
            return Task.CompletedTask;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void WriteOrDelete(RegistryKey key, string name, string? value)
    {
        if (value is null)
        {
            key.DeleteValue(name, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(name, value, RegistryValueKind.String);
        }
    }

    private static void NotifyChanged()
    {
        // 通知 WinINET 立即重新读取注册表，否则浏览器与应用需重启才生效。
        _ = InternetSetOption(IntPtr.Zero, InternetOptionSettingsChanged, IntPtr.Zero, 0);
        _ = InternetSetOption(IntPtr.Zero, InternetOptionRefresh, IntPtr.Zero, 0);
    }

    private static NetLensException Unsupported() => new(new ErrorInfo(
        ErrorKind.Unsupported,
        "proxy.system_proxy_unsupported",
        "当前平台不支持自动写入系统代理设置。",
        "请手动把系统代理指向 127.0.0.1:<代理端口>。"));

    [DllImport("wininet.dll", ExactSpelling = true, SetLastError = true)]
    private static extern bool InternetSetOption(IntPtr hInternet, int dwOption, IntPtr lpBuffer, int dwBufferLength);

    private readonly record struct PreviousRaw(int Enable, string? Server, string? Override);
}

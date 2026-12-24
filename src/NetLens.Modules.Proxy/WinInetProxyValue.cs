namespace NetLens.Modules.Proxy;

using NetLens.Kernel.Models;

/// <summary>
/// WinINET 注册表取值的格式化与解析（纯函数）：<c>ProxyServer</c> 支持 <c>host:port</c>
/// 与 <c>http=host:port;https=host:port</c> 两种写法；<c>ProxyOverride</c> 中的 <c>&lt;local&gt;</c> 对应
/// <see cref="SystemProxySettings.BypassLocal"/>。
/// </summary>
public static class WinInetProxyValue
{
    /// <summary><c>&lt;local&gt;</c> 标记：绕过所有不含点的本地地址。</summary>
    public const string LocalBypassToken = "<local>";

    /// <summary>把主机与端口格式化为 <c>ProxyServer</c> 取值。</summary>
    /// <param name="host">代理主机。</param>
    /// <param name="port">代理端口。</param>
    public static string FormatServer(string host, int port) => $"{host}:{port}";

    /// <summary>把代理设置格式化为 <c>ProxyOverride</c> 取值；无绕过项时返回 <c>null</c>（应删除该值）。</summary>
    /// <param name="settings">代理设置。</param>
    public static string? FormatOverride(SystemProxySettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(settings.BypassList))
        {
            foreach (var item in settings.BypassList.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (!item.Equals(LocalBypassToken, StringComparison.OrdinalIgnoreCase))
                {
                    parts.Add(item);
                }
            }
        }

        if (settings.BypassLocal)
        {
            parts.Add(LocalBypassToken);
        }

        return parts.Count == 0 ? null : string.Join(';', parts);
    }

    /// <summary>
    /// 解析 <c>ProxyServer</c> 取值（配合 <c>ProxyOverride</c>）；支持 <c>host:port</c> 与 per-protocol 写法，
    /// per-protocol 时优先取 http 再取 https 条目。解析失败返回 <c>false</c> 且 <paramref name="settings"/> 为 <c>null</c>。
    /// </summary>
    /// <param name="raw">注册表 <c>ProxyServer</c> 原值。</param>
    /// <param name="proxyOverride">注册表 <c>ProxyOverride</c> 原值。</param>
    /// <param name="settings">解析结果。</param>
    public static bool TryParseServer(string? raw, string? proxyOverride, out SystemProxySettings? settings)
    {
        settings = null;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        foreach (var entry in raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var value = entry;
            var separator = entry.IndexOf('=');
            if (separator >= 0)
            {
                var scheme = entry[..separator];
                if (!scheme.Equals("http", StringComparison.OrdinalIgnoreCase)
                    && !scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                value = entry[(separator + 1)..];
            }

            if (!TrySplitHostPort(value, out var host, out var port))
            {
                continue;
            }

            settings = new SystemProxySettings(host, port, StripLocalToken(proxyOverride), HasLocalToken(proxyOverride));
            return true;
        }

        return false;
    }

    private static bool TrySplitHostPort(string value, out string host, out int port)
    {
        host = string.Empty;
        port = 0;
        var colon = value.LastIndexOf(':');
        if (colon <= 0 || !int.TryParse(value[(colon + 1)..], out port) || port is <= 0 or > 65535)
        {
            return false;
        }

        host = value[..colon].Trim('[', ']');
        return host.Length > 0;
    }

    private static bool HasLocalToken(string? proxyOverride) =>
        proxyOverride is not null
        && proxyOverride.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(static item => item.Equals(LocalBypassToken, StringComparison.OrdinalIgnoreCase));

    private static string? StripLocalToken(string? proxyOverride)
    {
        if (string.IsNullOrWhiteSpace(proxyOverride))
        {
            return null;
        }

        var parts = proxyOverride
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(static item => !item.Equals(LocalBypassToken, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        return parts.Length == 0 ? null : string.Join(';', parts);
    }
}

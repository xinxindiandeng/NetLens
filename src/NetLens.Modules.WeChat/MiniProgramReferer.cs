namespace NetLens.Modules.WeChat;

using System.Globalization;

/// <summary>小程序请求归属（F313）：从 Referer 解析出的 appid / 版本 / 主机。</summary>
/// <param name="AppId">appid（<c>wx</c> + 16 位十六进制）。</param>
/// <param name="Version">包版本（路径第二段为纯数字时才有）。</param>
/// <param name="Host">Referer 主机。</param>
public sealed record MiniProgramRequestOwner(string AppId, int? Version, string Host);

/// <summary>
/// 小程序请求归属提取（F313）：微信小程序的网络请求 Referer 形如
/// <c>https://servicewechat.com/{appid}/{version}/page-frame.html</c>，据此把一条请求归属到具体小程序与版本。
/// 只做字符串解析，不联网、不查询、不猜测非 <c>servicewechat.com</c> 的域名。
/// </summary>
public static class MiniProgramReferer
{
    private const string ServiceHost = "servicewechat.com";

    /// <summary>解析 Referer；不是小程序请求（域名不符、appid 形态不符）返回 <c>null</c>。</summary>
    /// <param name="referer">Referer 头原文（可空）。</param>
    public static MiniProgramRequestOwner? TryParse(string? referer)
    {
        if (string.IsNullOrWhiteSpace(referer) || !Uri.TryCreate(referer, UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (!IsServiceHost(uri.Host))
        {
            return null;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0 || !V1MmwxDecryptor.LooksLikeAppId(segments[0]))
        {
            return null;
        }

        int? version = segments.Length > 1
            && int.TryParse(segments[1], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
        return new MiniProgramRequestOwner(segments[0], version, uri.Host);
    }

    private static bool IsServiceHost(string host) =>
        string.Equals(host, ServiceHost, StringComparison.OrdinalIgnoreCase)
        || host.EndsWith("." + ServiceHost, StringComparison.OrdinalIgnoreCase);
}

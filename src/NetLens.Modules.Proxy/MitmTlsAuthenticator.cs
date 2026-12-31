namespace NetLens.Modules.Proxy;

using System.Collections.Concurrent;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// HTTPS 解密（MITM，主文档 §4.4）：命中 CONNECT 时用根 CA 为主机动态签发证书，
/// 在客户端侧扮演服务器、在上游侧扮演客户端；握手完成后由调用方做明文双向中继。
/// ponytail: 不做协议嗅探，命中的 CONNECT 一律按 TLS 处理；客户端握手失败只记日志并断开（已读字节无法回放）。
/// </summary>
public sealed class MitmTlsAuthenticator : IDisposable
{
    private const string Category = "NetLens.Modules.Proxy.MitmTlsAuthenticator";
    private const int HostCertValidDays = 365;

    private readonly ICertificateAuthority _certificates;
    private readonly ModuleLogContext _log;
    private readonly IClock _clock;
    private readonly ConcurrentDictionary<string, X509Certificate2> _hostCertificates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>构造 MITM 认证器。</summary>
    /// <param name="certificates">证书颁发机构（必填）。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public MitmTlsAuthenticator(ICertificateAuthority certificates, ILogSink? log = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        _certificates = certificates;
        _log = new ModuleLogContext(log ?? NullLogSink.Instance, "M04", Category);
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>判断该 CONNECT 主机是否应解密：全局开关 + <see cref="ProxyOptions.InterceptHosts"/>（空为全部）+ 排除 <see cref="ProxyOptions.BypassHosts"/>。</summary>
    /// <param name="host">CONNECT 目标主机。</param>
    /// <param name="options">代理配置。</param>
    public static bool ShouldIntercept(string host, ProxyOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!options.EnableHttpsInterception || string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        if (MatchesAny(host, options.BypassHosts))
        {
            return false;
        }

        return options.InterceptHosts.Count == 0 || MatchesAny(host, options.InterceptHosts);
    }

    /// <summary>主机模式匹配：支持 <c>*</c> 通配（按首个星号前后缀匹配，不区分大小写）。</summary>
    /// <param name="host">主机名（域名或 IP 文本）。</param>
    /// <param name="pattern">匹配模式，如 <c>*.example.com</c> 或 <c>*</c>。</param>
    public static bool HostMatches(string host, string pattern)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(pattern))
        {
            return false;
        }

        var value = pattern.Trim();
        if (value == "*")
        {
            return true;
        }

        var star = value.IndexOf('*');
        if (star < 0)
        {
            return host.Equals(value, StringComparison.OrdinalIgnoreCase);
        }

        var prefix = value[..star];
        var suffix = value[(star + 1)..];
        return host.Length >= prefix.Length + suffix.Length
            && host.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && host.EndsWith(suffix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>客户端侧 TLS：以签发的主机证书扮演服务器；失败返回 <c>null</c> 并记日志。</summary>
    /// <param name="client">客户端原始流（TLS 记录层在其上建立）。</param>
    /// <param name="host">CONNECT 目标主机（用于签发证书）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<SslStream?> AuthenticateClientAsync(Stream client, string host, CancellationToken ct)
    {
        X509Certificate2 certificate;
        try
        {
            await _certificates.EnsureRootAsync(ct).ConfigureAwait(false);
            certificate = GetHostCertificate(host);
        }
        catch (Exception ex) when (ex is ArgumentException or CryptographicException or NetLensException)
        {
            WriteLog(LogLevel.Warn, LogEvents.ProxyProtocolError, $"签发主机证书失败（{host}）：{ex.GetType().Name}：{ex.Message}");
            return null;
        }

        var ssl = new SslStream(client, leaveInnerStreamOpen: true);
        try
        {
            await ssl.AuthenticateAsServerAsync(BuildServerOptions(certificate), ct).ConfigureAwait(false);
            return ssl;
        }
        catch (OperationCanceledException)
        {
            ssl.Dispose();
            throw;
        }
        catch (Exception ex) when (ex is AuthenticationException or IOException)
        {
            ssl.Dispose();
            WriteLog(LogLevel.Warn, LogEvents.ProxyConnectionAborted, $"客户端 TLS 握手失败（{host}）：{ex.GetType().Name}：{ex.Message}");
            return null;
        }
    }

    /// <summary>构造服务端 TLS 选项（由系统选择 TLS 1.2/1.3，不要求客户端证书；ALPN 同时提供 h2 与 HTTP/1.1）。</summary>
    /// <param name="certificate">主机证书。</param>
    public static SslServerAuthenticationOptions BuildServerOptions(X509Certificate2 certificate) => new()
    {
        ServerCertificate = certificate,
        ClientCertificateRequired = false,
        EnabledSslProtocols = SslProtocols.None,
        CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
        ApplicationProtocols = [SslApplicationProtocol.Http2, SslApplicationProtocol.Http11],
    };

    /// <summary>
    /// 上游侧 TLS：以客户端身份握手。MITM 需要读取明文，故不校验上游证书链（仅限用户自担风险的解密场景）。
    /// 失败抛 <see cref="AuthenticationException"/> / <see cref="IOException"/>，由调用方降级处理。
    /// </summary>
    /// <param name="upstream">已连接的上游原始流。</param>
    /// <param name="host">上游主机（同时作为 SNI）。</param>
    /// <param name="applicationProtocols">ALPN 协议列表（<c>null</c> 表示只提供 HTTP/1.1）；应与客户端协商结果保持一致。</param>
    /// <param name="ct">取消令牌。</param>
    public static async Task<Stream> ConnectUpstreamTlsAsync(
        Stream upstream,
        string host,
        IReadOnlyList<SslApplicationProtocol>? applicationProtocols,
        CancellationToken ct)
    {
#pragma warning disable CA5359 // MITM 必须接受上游证书才能读取明文；风险由启用解密的用户自担。
        var ssl = new SslStream(upstream, leaveInnerStreamOpen: true, (_, _, _, _) => true);
#pragma warning restore CA5359
        try
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = host,
                EnabledSslProtocols = SslProtocols.None,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                ApplicationProtocols = [.. applicationProtocols ?? [SslApplicationProtocol.Http11]],
            }, ct).ConfigureAwait(false);
            return ssl;
        }
        catch
        {
            ssl.Dispose();
            throw;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        foreach (var certificate in _hostCertificates.Values)
        {
            certificate.Dispose();
        }

        _hostCertificates.Clear();
    }

    private static bool MatchesAny(string host, IReadOnlyList<string> patterns)
    {
        foreach (var pattern in patterns)
        {
            if (HostMatches(host, pattern))
            {
                return true;
            }
        }

        return false;
    }

    private X509Certificate2 GetHostCertificate(string host)
    {
        if (_hostCertificates.TryGetValue(host, out var cached) && cached.NotAfter > _clock.UtcNow.UtcDateTime)
        {
            return cached;
        }

        var now = _clock.UtcNow;
        // 根 CA 的 NotBefore 是生成时刻，签发证书不能早于它（回调一天会被 API 拒绝）。
        var certificate = _certificates.IssueHostCertificate(host, now, now.AddDays(HostCertValidDays));
        // ponytail: 缓存不设上限，按访问过的主机数线性增长（远小于连接数）。
        _hostCertificates[host] = certificate;
        return certificate;
    }

    private void WriteLog(LogLevel level, string eventId, string message) => _log.Log(level, eventId, message);
}

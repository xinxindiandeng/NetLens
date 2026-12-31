namespace NetLens.Services.Tls;

using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

/// <summary>从包的 TLS Certificate 握手解析出的单张证书摘要（公钥信息与 PEM 均由 DER 重新编码，不含私钥）。</summary>
/// <param name="Subject">主题 DN。</param>
/// <param name="Issuer">颁发者 DN。</param>
/// <param name="SerialNumber">序列号（十六进制）。</param>
/// <param name="NotBefore">生效时间（UTC）。</param>
/// <param name="NotAfter">过期时间（UTC）。</param>
/// <param name="SignatureAlgorithm">签名算法。</param>
/// <param name="PublicKey">公钥算法与位数。</param>
/// <param name="SubjectAlternativeNames">主题备用名称（DNS / IP 列表，无则为「（无）」）。</param>
/// <param name="IsCa">是否为 CA 证书（BasicConstraints cA=true）。</param>
/// <param name="Sha256Fingerprint">DER 的 SHA-256 指纹（大写十六进制）。</param>
/// <param name="Pem">PEM 文本（BEGIN/END CERTIFICATE）。</param>
public sealed record TlsCertificateInfo(
    string Subject,
    string Issuer,
    string SerialNumber,
    DateTimeOffset NotBefore,
    DateTimeOffset NotAfter,
    string SignatureAlgorithm,
    string PublicKey,
    string SubjectAlternativeNames,
    bool IsCa,
    string Sha256Fingerprint,
    string Pem);

/// <summary>
/// TLS 证书链解析（acme.tls-tools 插件本体）：从包的原始字节扫描 TLS 握手记录（content_type=22），
/// 拼接握手消息并解析 Certificate（type=11）消息中的证书列表（兼容 TLS 1.2 与 TLS 1.3 明文 Certificate 布局）。
/// </summary>
/// <remarks>
/// 仅解析明文可见的 Certificate 握手：TLS 1.3 服务端证书在加密握手中时无法从包字节还原（返回空链）；
/// 解析器先按 TLS 1.2 布局尝试，失败再按 TLS 1.3 布局尝试，任一布局必须把整个证书列表完整消费才算成功。
/// </remarks>
public static class TlsCertificateChain
{
    /// <summary>扫描包原始字节中的 TLS Certificate 握手并解析证书链（顺序与线上一致：叶证书在前）。</summary>
    /// <param name="bytes">包原始字节（可含以太网 / IP / TCP 头）。</param>
    /// <returns>解析出的证书链；未找到可解析的 Certificate 握手时返回空列表。</returns>
    public static List<TlsCertificateInfo> Parse(ReadOnlySpan<byte> bytes)
    {
        var result = new List<TlsCertificateInfo>();
        if (bytes.Length < 5)
        {
            return result;
        }

        for (var i = 0; i + 5 <= bytes.Length; i++)
        {
            if (bytes[i] != 0x16 || bytes[i + 1] != 0x03 || bytes[i + 2] > 0x04)
            {
                continue;
            }

            // 收集从该记录起连续的握手记录载荷：握手消息可跨多条 TLS 记录（同类型 22）分片
            var handshake = new List<byte>();
            var pos = i;
            var records = 0;
            while (pos + 5 <= bytes.Length && bytes[pos] == 0x16 && bytes[pos + 1] == 0x03 && bytes[pos + 2] <= 0x04)
            {
                var length = (bytes[pos + 3] << 8) | bytes[pos + 4];
                if (length == 0 || pos + 5 + length > bytes.Length)
                {
                    break;
                }

                for (var k = 0; k < length; k++)
                {
                    handshake.Add(bytes[pos + 5 + k]);
                }

                pos += 5 + length;
                records++;
            }

            if (records == 0)
            {
                continue;
            }

            if (TryParseHandshake(handshake, result))
            {
                return result;
            }

            i = pos - 1;
        }

        return result;
    }

    /// <summary>把证书链拼成 PEM 文本（每张证书一段，结尾带换行）。</summary>
    /// <param name="chain">证书链。</param>
    public static string ToPem(IReadOnlyList<TlsCertificateInfo> chain)
    {
        ArgumentNullException.ThrowIfNull(chain);
        return string.Concat(chain.Select(static item => item.Pem.TrimEnd() + "\n"));
    }

    private static bool TryParseHandshake(List<byte> handshake, List<TlsCertificateInfo> certs)
    {
        var pos = 0;
        while (pos + 4 <= handshake.Count)
        {
            var type = handshake[pos];
            var length = (handshake[pos + 1] << 16) | (handshake[pos + 2] << 8) | handshake[pos + 3];
            if (length <= 0 || pos + 4 + length > handshake.Count)
            {
                return false;
            }

            if (type == 11 && TryParseCertificateMessage(handshake.GetRange(pos + 4, length).ToArray(), certs))
            {
                return true;
            }

            pos += 4 + length;
        }

        return false;
    }

    private static bool TryParseCertificateMessage(byte[] body, List<TlsCertificateInfo> certs)
    {
        var span = body.AsSpan();

        // TLS 1.2：certificate_list_length(3) + [cert_length(3) + DER]*
        if (span.Length >= 3)
        {
            var listLength = (span[0] << 16) | (span[1] << 8) | span[2];
            if (listLength > 0 && 3 + listLength <= span.Length && TryReadCertificateList(span.Slice(3, listLength), tls13: false, certs))
            {
                return true;
            }
        }

        // TLS 1.3：request_context_length(1) + request_context + list_length(3) + [cert_length(3) + DER + extensions_length(2) + extensions]*
        if (span.Length >= 4)
        {
            var contextLength = span[0];
            var offset = 1 + contextLength;
            if (offset + 3 <= span.Length)
            {
                var listLength = (span[offset] << 16) | (span[offset + 1] << 8) | span[offset + 2];
                if (listLength > 0 && offset + 3 + listLength <= span.Length && TryReadCertificateList(span.Slice(offset + 3, listLength), tls13: true, certs))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool TryReadCertificateList(ReadOnlySpan<byte> list, bool tls13, List<TlsCertificateInfo> certs)
    {
        var pos = 0;
        var parsed = new List<TlsCertificateInfo>();
        while (pos + 3 <= list.Length)
        {
            var certLength = (list[pos] << 16) | (list[pos + 1] << 8) | list[pos + 2];
            pos += 3;
            if (certLength <= 0 || pos + certLength > list.Length)
            {
                return false;
            }

            var der = list.Slice(pos, certLength).ToArray();
            pos += certLength;
            if (tls13)
            {
                if (pos + 2 > list.Length)
                {
                    return false;
                }

                var extensionsLength = (list[pos] << 8) | list[pos + 1];
                pos += 2;
                if (pos + extensionsLength > list.Length)
                {
                    return false;
                }

                pos += extensionsLength;
            }

            if (!TryDescribe(der, out var info))
            {
                return false;
            }

            parsed.Add(info);
        }

        if (pos != list.Length || parsed.Count == 0)
        {
            return false;
        }

        certs.AddRange(parsed);
        return true;
    }

    private static bool TryDescribe(byte[] der, out TlsCertificateInfo info)
    {
        try
        {
            using var certificate = X509CertificateLoader.LoadCertificate(der);
            var keySize = certificate.GetRSAPublicKey()?.KeySize
                ?? certificate.GetECDsaPublicKey()?.KeySize
                ?? certificate.GetECDiffieHellmanPublicKey()?.KeySize
                ?? 0;
            var publicKey = string.Create(
                CultureInfo.InvariantCulture,
                $"{(certificate.PublicKey.Oid.FriendlyName ?? certificate.PublicKey.Oid.Value ?? "未知")} {keySize} 位");
            info = new TlsCertificateInfo(
                certificate.Subject,
                certificate.Issuer,
                certificate.SerialNumber,
                new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero),
                new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero),
                certificate.SignatureAlgorithm.FriendlyName ?? certificate.SignatureAlgorithm.Value ?? "未知",
                publicKey,
                FormatSubjectAlternativeNames(certificate),
                certificate.Extensions.OfType<X509BasicConstraintsExtension>().Any(static extension => extension.CertificateAuthority),
                Convert.ToHexString(SHA256.HashData(der)),
                certificate.ExportCertificatePem());
            return true;
        }
        catch (CryptographicException)
        {
            info = null!;
            return false;
        }
    }

    private static string FormatSubjectAlternativeNames(X509Certificate2 certificate)
    {
        var names = new List<string>();
        foreach (var extension in certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>())
        {
            try
            {
                names.AddRange(extension.EnumerateDnsNames().Select(static name => "DNS:" + name));
                names.AddRange(extension.EnumerateIPAddresses().Select(static address => "IP:" + address));
            }
            catch (CryptographicException)
            {
                // SAN 扩展格式异常时忽略，不影响其余字段展示
            }
        }

        return names.Count == 0 ? "（无）" : string.Join("、", names);
    }
}

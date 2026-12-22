namespace NetLens.Services.Toolbox;

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

/// <summary>协议工具箱：TLS / QUIC 类工具（证书、SNI 提取、密钥日志校验、QUIC 版本、RTT 估算）。</summary>
public static partial class ProtocolToolbox
{
    private static readonly Dictionary<string, (int MinBytes, int MaxBytes)> KeyLogLabels = new(StringComparer.Ordinal)
    {
        ["CLIENT_RANDOM"] = (48, 48),
        ["CLIENT_EARLY_TRAFFIC_SECRET"] = (32, 48),
        ["CLIENT_HANDSHAKE_TRAFFIC_SECRET"] = (32, 48),
        ["SERVER_HANDSHAKE_TRAFFIC_SECRET"] = (32, 48),
        ["CLIENT_TRAFFIC_SECRET_0"] = (32, 48),
        ["SERVER_TRAFFIC_SECRET_0"] = (32, 48),
        ["EXPORTER_SECRET"] = (32, 48),
        ["EARLY_SECRET"] = (32, 48),
    };

    private static readonly Dictionary<uint, string> QuicVersionNames = new()
    {
        [0x00000001] = "QUIC v1（RFC 9000）",
        [0x6b3343cf] = "QUIC v2（RFC 9369）",
        [0x51303433] = "gQUIC Q043（Google QUIC，已淘汰）",
        [0x51303436] = "gQUIC Q046（Google QUIC，已淘汰）",
        [0x51303530] = "gQUIC Q050（Google QUIC，已淘汰）",
        [0x51303939] = "gQUIC Q099（Google QUIC，已淘汰）",
    };

    /// <summary>证书解析：粘贴 PEM 证书或 Base64 DER，输出主题 / 颁发者 / 有效期 / 公钥 / SAN（不联网、不校验证书链）。</summary>
    internal static string Cert(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先粘贴 PEM 证书（-----BEGIN CERTIFICATE-----）或 Base64 DER 内容。");
        }

        byte[] der;
        if (text.Contains("-----BEGIN", StringComparison.Ordinal))
        {
            var builder = new StringBuilder(text.Length);
            foreach (var line in text.Split('\n'))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith("-----", StringComparison.Ordinal))
                {
                    continue;
                }

                builder.Append(trimmed);
            }

            try
            {
                der = Convert.FromBase64String(builder.ToString());
            }
            catch (FormatException)
            {
                throw new FormatException("PEM 内容不是有效的 Base64（请检查证书是否完整复制）。");
            }
        }
        else
        {
            var compact = text.Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace("\r", string.Empty, StringComparison.Ordinal)
                .Replace("\n", string.Empty, StringComparison.Ordinal)
                .Replace("\t", string.Empty, StringComparison.Ordinal);
            try
            {
                der = Convert.FromBase64String(compact);
            }
            catch (FormatException)
            {
                throw new FormatException("输入既不是 PEM 证书，也不是有效的 Base64 DER。");
            }
        }

        X509Certificate2 certificate;
        try
        {
            certificate = X509CertificateLoader.LoadCertificate(der);
        }
        catch (CryptographicException ex)
        {
            throw new FormatException($"证书解析失败：{ex.Message}");
        }

        using (certificate)
        {
            var builder = new StringBuilder();
            builder.Append("主题（Subject）：").AppendLine(certificate.Subject);
            builder.Append("颁发者（Issuer）：").AppendLine(certificate.Issuer);
            builder.Append("序列号：").AppendLine(certificate.SerialNumber);
            builder.Append("生效时间：").AppendLine(certificate.NotBefore.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture));
            builder.Append("过期时间：").AppendLine(certificate.NotAfter.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture));
            builder.Append("签名算法：").AppendLine(certificate.SignatureAlgorithm.FriendlyName ?? certificate.SignatureAlgorithm.Value ?? "未知");
            var keySize = certificate.GetRSAPublicKey()?.KeySize
                ?? certificate.GetECDsaPublicKey()?.KeySize
                ?? certificate.GetECDiffieHellmanPublicKey()?.KeySize
                ?? 0;
            builder.Append("公钥：").Append(certificate.PublicKey.Oid.FriendlyName ?? certificate.PublicKey.Oid.Value ?? "未知")
                .Append(' ').Append(keySize.ToString(CultureInfo.InvariantCulture)).AppendLine(" 位");
            builder.Append("SAN（主题备用名称）：").AppendLine(FormatSubjectAlternativeNames(certificate));
            if (string.Equals(certificate.Subject, certificate.Issuer, StringComparison.Ordinal))
            {
                builder.AppendLine("提示：主题与颁发者相同，这是自签名证书（本地工具不校验证书链与信任状态）。");
            }

            return builder.ToString().TrimEnd();
        }
    }

    /// <summary>SNI 提取：输入 ClientHello 的 Hex（可含整帧头），扫描出 ClientHello 并提取 SNI / ALPN / 版本。</summary>
    internal static string Sni(string text)
    {
        var bytes = ParseHex(text);
        if (!TryFindClientHello(bytes, out var recordOffset, out var helloStart, out var helloLength))
        {
            throw new FormatException("没有在输入中找到 TLS ClientHello（需要 16 03 0x … 01 的握手记录，可含整帧头）。");
        }

        var end = Math.Min(bytes.Length, helloStart + helloLength);
        var pos = helloStart;
        EnsureRemaining(pos, 2, end, "客户端版本");
        var clientVersion = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos));
        pos += 2 + 32;

        EnsureRemaining(pos, 1, end, "会话 ID 长度");
        var sessionIdLength = bytes[pos];
        pos += 1;
        EnsureRemaining(pos, sessionIdLength, end, "会话 ID");
        pos += sessionIdLength;

        EnsureRemaining(pos, 2, end, "密码套件长度");
        var cipherLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos));
        pos += 2;
        EnsureRemaining(pos, cipherLength, end, "密码套件列表");
        var ciphers = new List<ushort>(cipherLength / 2);
        for (var i = 0; i + 1 < cipherLength; i += 2)
        {
            ciphers.Add(BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + i)));
        }

        pos += cipherLength;

        EnsureRemaining(pos, 1, end, "压缩方法长度");
        var compressionLength = bytes[pos];
        pos += 1;
        EnsureRemaining(pos, compressionLength, end, "压缩方法列表");
        pos += compressionLength;

        string? sni = null;
        var alpn = new List<string>();
        var supportedVersions = new List<ushort>();
        var extensionCount = 0;
        if (pos + 2 <= end)
        {
            var extensionsLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos));
            pos += 2;
            var extensionsEnd = Math.Min(end, pos + extensionsLength);
            while (pos + 4 <= extensionsEnd)
            {
                var extensionType = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos));
                var extensionLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos + 2));
                pos += 4;
                if (pos + extensionLength > extensionsEnd)
                {
                    break;
                }

                extensionCount++;
                var data = bytes.AsSpan(pos, extensionLength);
                switch (extensionType)
                {
                    case 0x0000:
                        sni = ParseServerName(data, sni);
                        break;
                    case 0x0010:
                        ParseAlpn(data, alpn);
                        break;
                    case 0x002B:
                        ParseSupportedVersions(data, supportedVersions);
                        break;
                }

                pos += extensionLength;
            }
        }

        var recordVersion = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(recordOffset + 1));
        var builder = new StringBuilder();
        builder.Append("ClientHello：记录偏移 ").Append(recordOffset).Append("，握手体 ")
            .Append(helloLength.ToString(CultureInfo.InvariantCulture)).AppendLine(" B");
        builder.Append("记录版本：").AppendLine(VersionName(recordVersion) + "（ClientHello 兼容值，实际以 supported_versions 为准）");
        builder.Append("客户端版本：").AppendLine(VersionName(clientVersion));
        builder.Append("SNI：").AppendLine(sni ?? "（未携带）");
        builder.Append("ALPN：").AppendLine(alpn.Count == 0 ? "（未携带）" : string.Join(", ", alpn));
        builder.Append("supported_versions：").AppendLine(supportedVersions.Count == 0
            ? "（未携带）"
            : string.Join(", ", supportedVersions.Select(VersionName)));
        builder.Append("密码套件：").Append(ciphers.Count.ToString(CultureInfo.InvariantCulture)).Append(" 个（")
            .Append(string.Join(", ", ciphers.Select(cipher => "0x" + cipher.ToString("X4", CultureInfo.InvariantCulture))))
            .AppendLine("）");
        builder.Append("扩展：").Append(extensionCount.ToString(CultureInfo.InvariantCulture)).AppendLine(" 个");
        return builder.ToString().TrimEnd();
    }

    /// <summary>密钥日志校验：逐行检查 SSLKEYLOGFILE 的标签、client_random 与密钥长度（不回显密钥内容）。</summary>
    internal static string KeyLog(string text)
    {
        var builder = new StringBuilder();
        var index = 0;
        var valid = 0;
        var invalid = 0;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#'))
            {
                continue;
            }

            index++;
            var parts = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            builder.Append("第 ").Append(index).Append(" 行：").AppendLine(parts.Length > 0 ? parts[0] : "（空）");
            if (parts.Length != 3)
            {
                invalid++;
                builder.Append("  结论：无效 —— 应为 3 列（标签 client_random 密钥），实际 ").Append(parts.Length).AppendLine(" 列。");
                continue;
            }

            var label = parts[0];
            if (!KeyLogLabels.TryGetValue(label, out var expected))
            {
                invalid++;
                builder.AppendLine("  结论：无效 —— 未知标签（常见：CLIENT_RANDOM、CLIENT_HANDSHAKE_TRAFFIC_SECRET、SERVER_TRAFFIC_SECRET_0 等）。");
                continue;
            }

            if (!IsHexOfByteLength(parts[1], 32))
            {
                invalid++;
                builder.Append("  结论：无效 —— client_random 应为 32 B（64 位十六进制），当前 ").Append(parts[1].Length).AppendLine(" 个字符。");
                continue;
            }

            if (!LooksLikeHex(parts[2]))
            {
                invalid++;
                builder.AppendLine("  结论：无效 —— 密钥不是合法的十六进制串。");
                continue;
            }

            var secretBytes = parts[2].Length / 2;
            if (secretBytes < expected.MinBytes || secretBytes > expected.MaxBytes)
            {
                invalid++;
                builder.Append("  结论：无效 —— 密钥长度 ").Append(secretBytes).Append(" B 与标签「").Append(label).Append("」不符（预期 ")
                    .Append(expected.MinBytes == expected.MaxBytes
                        ? expected.MinBytes.ToString(CultureInfo.InvariantCulture)
                        : $"{expected.MinBytes}–{expected.MaxBytes}")
                    .AppendLine(" B）。");
                continue;
            }

            valid++;
            builder.Append("  client_random：").Append(parts[1][..8].ToUpperInvariant()).Append("…（32 B）").AppendLine();
            builder.Append("  密钥：已隐藏（").Append(secretBytes).Append(" B，长度符合）").AppendLine();
            builder.AppendLine("  结论：有效");
        }

        if (index == 0)
        {
            throw new FormatException("请粘贴 SSLKEYLOGFILE 内容（每行：标签 client_random 密钥）。");
        }

        builder.Append("汇总：有效 ").Append(valid).Append(" 行，无效 ").Append(invalid).AppendLine(" 行。");
        builder.Append("提示：密钥内容不回显；TLS 1.3 流量密钥通常 32 B（AES-128）或 48 B（AES-256），CLIENT_RANDOM 的主密钥固定 48 B。");
        return builder.ToString().TrimEnd();
    }

    /// <summary>QUIC 版本查询：输入 0x00000001 / 0x6b3343cf / v1 / draft-29 等。</summary>
    internal static string QuicVersion(string text)
    {
        var raw = text.Trim();
        var lower = raw.ToLowerInvariant();
        uint value;
        if (lower is "v1" or "quicv1" or "quic v1")
        {
            value = 0x00000001;
        }
        else if (lower is "v2" or "quicv2" or "quic v2")
        {
            value = 0x6b3343cf;
        }
        else if (lower.StartsWith("draft-", StringComparison.Ordinal)
            && int.TryParse(lower[6..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var draft)
            && draft is >= 1 and <= 99)
        {
            value = 0xff000000u | (uint)draft;
        }
        else
        {
            var hex = raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? raw[2..] : raw;
            if (hex.Length is 0 or > 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value))
            {
                throw new FormatException($"QUIC 版本应为 32 位十六进制数（如 0x00000001、0x6b3343cf）或 v1 / v2 / draft-29，当前：{text}。");
            }
        }

        var (name, status) = DescribeQuicVersion(value);
        return $"QUIC 版本 0x{value.ToString("X8", CultureInfo.InvariantCulture)}：{name}\n状态：{status}";
    }

    /// <summary>RTT 估算：输入三次握手时间（ms，空格分隔：SYN SYN-ACK ACK）。</summary>
    internal static string Rtt(string text)
    {
        var parts = text.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is < 2 or > 3)
        {
            throw new FormatException("RTT 估算需要 2 或 3 个时间（ms，空格分隔：SYN SYN-ACK ACK），如 12 24 26。");
        }

        var times = new double[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out times[i]) || times[i] < 0)
            {
                throw new FormatException($"第 {i + 1} 个时间不是非负数字（ms）：{parts[i]}。");
            }
        }

        if (times[1] < times[0])
        {
            throw new FormatException("SYN-ACK 时间不能早于 SYN 时间（t2 ≥ t1）。");
        }

        if (parts.Length == 3 && times[2] < times[1])
        {
            throw new FormatException("ACK 时间不能早于 SYN-ACK 时间（t3 ≥ t2）。");
        }

        var builder = new StringBuilder();
        builder.Append("t1（SYN 发出）：").Append(FormatMs(times[0])).AppendLine();
        builder.Append("t2（SYN-ACK 收到）：").Append(FormatMs(times[1])).AppendLine();
        if (parts.Length == 3)
        {
            builder.Append("t3（ACK 发出）：").Append(FormatMs(times[2])).AppendLine();
        }

        builder.Append("RTT（t2 − t1）：").Append(FormatMs(times[1] - times[0])).AppendLine();
        if (parts.Length == 3)
        {
            builder.Append("对端处理 / 排队（t3 − t2）：").Append(FormatMs(times[2] - times[1])).AppendLine();
            builder.Append("握手总耗时（t3 − t1）：").Append(FormatMs(times[2] - times[0])).AppendLine();
        }

        builder.Append("说明：RTT 取 SYN 与 SYN-ACK 的时间差（不含对端应用层处理）；若时间来自抓包，请确认三点在同一时钟源。");
        return builder.ToString().TrimEnd();
    }

    private static string FormatMs(double value) => value.ToString("0.###", CultureInfo.InvariantCulture) + " ms";

    private static string FormatSubjectAlternativeNames(X509Certificate2 certificate)
    {
        var names = new List<string>();
        foreach (var extension in certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>())
        {
            try
            {
                names.AddRange(extension.EnumerateDnsNames().Select(name => "DNS:" + name));
                names.AddRange(extension.EnumerateIPAddresses().Select(address => "IP:" + address));
            }
            catch (CryptographicException)
            {
                // SAN 扩展格式异常时忽略，不影响其余字段展示。
            }
        }

        return names.Count == 0 ? "（无）" : string.Join("、", names);
    }

    private static bool TryFindClientHello(byte[] bytes, out int recordOffset, out int helloStart, out int helloLength)
    {
        var partial = -1;
        for (var i = 0; i + 9 <= bytes.Length; i++)
        {
            if (bytes[i] != 0x16 || bytes[i + 1] != 0x03 || bytes[i + 2] > 0x04 || bytes[i + 5] != 0x01)
            {
                continue;
            }

            var length = (bytes[i + 6] << 16) | (bytes[i + 7] << 8) | bytes[i + 8];
            if (length < 38)
            {
                continue;
            }

            if (i + 9 + length <= bytes.Length)
            {
                recordOffset = i;
                helloStart = i + 9;
                helloLength = length;
                return true;
            }

            if (partial < 0)
            {
                partial = i;
            }
        }

        if (partial >= 0)
        {
            recordOffset = partial;
            helloStart = partial + 9;
            helloLength = (bytes[partial + 6] << 16) | (bytes[partial + 7] << 8) | bytes[partial + 8];
            return true;
        }

        recordOffset = 0;
        helloStart = 0;
        helloLength = 0;
        return false;
    }

    private static void EnsureRemaining(int pos, int count, int end, string what)
    {
        if (count < 0 || pos < 0 || pos + count > end)
        {
            throw new FormatException($"ClientHello 数据被截断（{what} 需要 {count} B，剩余 {Math.Max(0, end - pos)} B）。");
        }
    }

    private static string? ParseServerName(ReadOnlySpan<byte> data, string? current)
    {
        if (current is not null || data.Length < 2)
        {
            return current;
        }

        var listLength = BinaryPrimitives.ReadUInt16BigEndian(data);
        var pos = 2;
        var end = Math.Min(data.Length, 2 + listLength);
        while (pos + 3 <= end)
        {
            var nameType = data[pos];
            var nameLength = BinaryPrimitives.ReadUInt16BigEndian(data[(pos + 1)..]);
            pos += 3;
            if (pos + nameLength > end)
            {
                break;
            }

            if (nameType == 0)
            {
                return Encoding.ASCII.GetString(data.Slice(pos, nameLength));
            }

            pos += nameLength;
        }

        return current;
    }

    private static void ParseAlpn(ReadOnlySpan<byte> data, List<string> alpn)
    {
        if (data.Length < 2)
        {
            return;
        }

        var listLength = BinaryPrimitives.ReadUInt16BigEndian(data);
        var pos = 2;
        var end = Math.Min(data.Length, 2 + listLength);
        while (pos < end)
        {
            var length = data[pos];
            pos++;
            if (length == 0 || pos + length > end)
            {
                break;
            }

            alpn.Add(Encoding.ASCII.GetString(data.Slice(pos, length)));
            pos += length;
        }
    }

    private static void ParseSupportedVersions(ReadOnlySpan<byte> data, List<ushort> versions)
    {
        if (data.Length < 1)
        {
            return;
        }

        var listLength = data[0];
        var pos = 1;
        var end = Math.Min(data.Length, 1 + listLength);
        while (pos + 1 < end)
        {
            versions.Add(BinaryPrimitives.ReadUInt16BigEndian(data[pos..]));
            pos += 2;
        }
    }

    private static string VersionName(ushort version) => version switch
    {
        0x0300 => "SSL 3.0 (0x0300)",
        0x0301 => "TLS 1.0 (0x0301)",
        0x0302 => "TLS 1.1 (0x0302)",
        0x0303 => "TLS 1.2 (0x0303)",
        0x0304 => "TLS 1.3 (0x0304)",
        _ => $"未知版本 0x{version.ToString("X4", CultureInfo.InvariantCulture)}",
    };

    private static bool IsHexOfByteLength(string text, int byteLength) =>
        text.Length == byteLength * 2 && text.All(Uri.IsHexDigit);

    private static (string Name, string Status) DescribeQuicVersion(uint value)
    {
        if (value == 0)
        {
            return ("版本协商 / 保留（0x00000000）", "Version Negotiation 包版本字段为 0");
        }

        if (QuicVersionNames.TryGetValue(value, out var known))
        {
            return (known, "IETF 标准（已定稿）");
        }

        if ((value & 0xff000000u) == 0xff000000u && (value & 0x00ffffffu) is >= 1 and <= 99)
        {
            var draft = value & 0xff;
            return ($"IETF 草案 draft-{draft.ToString(CultureInfo.InvariantCulture)}", "草案版本（实验性，已淘汰，仅历史抓包可见）");
        }

        if ((value & 0x0f0f0f0fu) == 0x0a0a0a0au)
        {
            return ("GREASE 保留版本", "RFC 9000 §15 保留版本（防止协议僵化，不用于真实连接）");
        }

        return ("未知版本（本地表未收录）", "未知版本会触发版本协商（Version Negotiation），常见于新草案或私有实现");
    }
}

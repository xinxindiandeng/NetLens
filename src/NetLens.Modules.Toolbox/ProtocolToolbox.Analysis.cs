namespace NetLens.Services.Toolbox;

using System.Buffers.Binary;
using System.Globalization;
using System.Text;

/// <summary>
/// 协议工具箱：分析类工具（DoH 构造、TCP 序号分析、流重组视图、QUIC 连接 ID、Protobuf 裸解码、gRPC 帧、字段表解码草稿）。
/// 全部本地纯计算，不发起网络请求、不执行生成代码。
/// </summary>
public static partial class ProtocolToolbox
{
    private static readonly Dictionary<string, ushort> DohQueryTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["A"] = 1,
        ["NS"] = 2,
        ["CNAME"] = 5,
        ["MX"] = 15,
        ["TXT"] = 16,
        ["AAAA"] = 28,
        ["SRV"] = 33,
        ["SVCB"] = 64,
        ["HTTPS"] = 65,
        ["ANY"] = 255,
    };

    private static readonly Dictionary<string, string> DraftTypes = new(StringComparer.Ordinal)
    {
        ["u8"] = "1",
        ["u16"] = "2",
        ["u16le"] = "2",
        ["u32"] = "4",
        ["u32le"] = "4",
        ["u64"] = "8",
        ["u64le"] = "8",
        ["i16"] = "2",
        ["i16le"] = "2",
        ["i32"] = "4",
        ["i32le"] = "4",
        ["ascii"] = "任意",
        ["utf8"] = "任意",
        ["bytes"] = "任意",
    };

    /// <summary>DoH 请求构造（RFC 8484）：按域名与查询类型生成 DNS 查询报文、Base64URL 与 GET URL，不发起请求。</summary>
    internal static string Doh(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先输入域名（可加查询类型，如 example.com 或 example.com AAAA）。");
        }

        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 2)
        {
            throw new FormatException("输入格式：域名 [查询类型]，例如 example.com AAAA。");
        }

        var domain = parts[0].TrimEnd('.');
        if (domain.Length == 0)
        {
            throw new FormatException("域名不能为空。");
        }

        var typeName = parts.Length == 2 ? parts[1] : "A";
        ushort queryType;
        if (!DohQueryTypes.TryGetValue(typeName, out queryType)
            && !ushort.TryParse(typeName, NumberStyles.Integer, CultureInfo.InvariantCulture, out queryType))
        {
            throw new FormatException($"查询类型不支持：{typeName}（可用 A / AAAA / TXT / MX / CNAME / HTTPS / SRV / SVCB / ANY 或数字）。");
        }

        var wire = BuildDnsQuery(domain, queryType);
        var base64Url = Convert.ToBase64String(wire).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var typeLabel = DnsTypeNotes.TryGetValue(queryType, out var note)
            ? note.Split('：')[0]
            : $"TYPE{queryType.ToString(CultureInfo.InvariantCulture)}";

        var builder = new StringBuilder();
        builder.AppendLine("DoH 请求构造（RFC 8484 · 本地生成示例，不发起任何网络请求）");
        builder.Append("域名：").Append(domain).Append("    查询类型：").Append(typeLabel)
            .Append('（').Append(queryType.ToString(CultureInfo.InvariantCulture)).AppendLine("）");
        builder.Append("DNS 查询报文（").Append(wire.Length.ToString(CultureInfo.InvariantCulture)).Append(" B）：").AppendLine(ToHex(wire));
        builder.Append("Base64URL（无填充）：").AppendLine(base64Url);
        builder.Append("GET URL：https://dns.google/dns-query?dns=").AppendLine(base64Url);
        builder.AppendLine("请求头：accept: application/dns-message");
        builder.Append("POST 说明：Content-Type: application/dns-message；请求体 = 上面 ").Append(wire.Length.ToString(CultureInfo.InvariantCulture))
            .AppendLine(" B 的 DNS 查询报文（Base64URL 解码后）。");
        return builder.ToString().TrimEnd();
    }

    /// <summary>TCP 序列号分析：输入 seq len expect [window]，判断按序 / 乱序 / 重传 / 部分重叠与窗口越界。</summary>
    internal static string Seq(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先输入 seq len expect [window]（空格分隔，如 100 200 300 1000）。");
        }

        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is < 3 or > 4)
        {
            throw new FormatException("输入格式：seq len expect [window]（单位字节，相对序号）。");
        }

        var values = new long[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out values[i]) || values[i] < 0)
            {
                throw new FormatException($"第 {i + 1} 个数值不是非负整数：{parts[i]}。");
            }
        }

        var seq = values[0];
        var length = values[1];
        var expect = values[2];
        var window = parts.Length == 4 ? values[3] : -1;
        var end = seq + length;

        var builder = new StringBuilder();
        builder.AppendLine("TCP 序号分析（相对序号，单位字节）");
        builder.Append("输入：seq=").Append(seq.ToString(CultureInfo.InvariantCulture))
            .Append(" len=").Append(length.ToString(CultureInfo.InvariantCulture))
            .Append(" expect=").Append(expect.ToString(CultureInfo.InvariantCulture));
        if (window >= 0)
        {
            builder.Append(" window=").Append(window.ToString(CultureInfo.InvariantCulture));
        }

        builder.AppendLine();
        if (seq == expect)
        {
            builder.AppendLine(length == 0 ? "判定：按序到达（零长度段：SYN / FIN 等）" : "判定：按序到达（可立即交付）");
            builder.Append("下一期望序号：").Append(end.ToString(CultureInfo.InvariantCulture));
        }
        else if (seq > expect)
        {
            var gap = seq - expect;
            builder.Append("判定：乱序（前方缺 ").Append(gap.ToString(CultureInfo.InvariantCulture))
                .Append(" B：").Append(expect.ToString(CultureInfo.InvariantCulture))
                .Append('–').Append((seq - 1).ToString(CultureInfo.InvariantCulture)).AppendLine("）");
            if (window >= 0)
            {
                var windowEnd = expect + window;
                if (seq >= windowEnd)
                {
                    builder.Append("接收窗口：段起点已超出窗口（window=").Append(window.ToString(CultureInfo.InvariantCulture)).AppendLine("），将被丢弃并重发 ACK。");
                }
                else if (end > windowEnd)
                {
                    builder.Append("接收窗口：段尾超出窗口 ").Append((end - windowEnd).ToString(CultureInfo.InvariantCulture)).AppendLine(" B，超出部分需丢弃或缩窗。");
                }
                else
                {
                    builder.AppendLine("接收窗口：段完全落在窗口内，可先入乱序缓冲等待缺口。");
                }
            }

            builder.Append("下一期望序号：").Append(expect.ToString(CultureInfo.InvariantCulture)).Append("（等待缺口补齐后再前移）");
        }
        else if (end <= expect)
        {
            builder.Append("判定：完全重传（旧数据，长度 ").Append(length.ToString(CultureInfo.InvariantCulture)).AppendLine(" B 全部已接收）");
            builder.Append("下一期望序号：").Append(expect.ToString(CultureInfo.InvariantCulture)).Append("（不变）");
        }
        else
        {
            builder.Append("判定：部分重叠（前 ").Append((expect - seq).ToString(CultureInfo.InvariantCulture))
                .Append(" B 为已接收重传，新增 ").Append((end - expect).ToString(CultureInfo.InvariantCulture)).AppendLine(" B）");
            builder.Append("下一期望序号：").Append(end.ToString(CultureInfo.InvariantCulture));
        }

        builder.AppendLine();
        builder.Append("说明：序列号按 32 位回绕，本工具按相对序号线性比较；零长度段不占序号空间。");
        return builder.ToString().TrimEnd();
    }

    /// <summary>流重组视图（只读）：按「序号 Hex」分段列表排序重组，标出缺口、重叠与重传。</summary>
    internal static string Stream(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("请粘贴分段列表，每行：序号 Hex（如 100 48656c6c6f）。");
        }

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var segments = new List<StreamSegment>();
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex];
            if (line.StartsWith('#'))
            {
                continue;
            }

            var tokens = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (tokens.Length < 2)
            {
                throw new FormatException($"第 {lineIndex + 1} 行格式错误：应为「序号 Hex」（如 100 48656c6c6f）。");
            }

            if (!long.TryParse(tokens[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seq) || seq < 0)
            {
                throw new FormatException($"第 {lineIndex + 1} 行的序号不是非负整数：{tokens[0]}。");
            }

            var hex = string.Concat(tokens[1..]);
            byte[] data;
            try
            {
                data = ParseHex(hex);
            }
            catch (FormatException ex)
            {
                throw new FormatException($"第 {lineIndex + 1} 行：{ex.Message}");
            }

            segments.Add(new StreamSegment(seq, data));
        }

        if (segments.Count == 0)
        {
            throw new FormatException("没有有效分段：请至少给出一行「序号 Hex」。");
        }

        var ordered = segments.OrderBy(static segment => segment.Seq).ThenBy(static segment => segment.Data.Length).ToList();
        var min = ordered[0].Seq;
        var max = ordered.Max(static segment => segment.Seq + segment.Data.Length);
        var span = max - min;
        if (span > 1_048_576)
        {
            throw new FormatException($"序号跨度 {span.ToString(CultureInfo.InvariantCulture)} B 超过 1 MB 上限，请只粘贴相邻分段。");
        }

        var buffer = new byte[span];
        var covered = new bool[span];
        var reassembled = 0;
        var overlapCount = 0;
        for (var i = 0; i < ordered.Count; i++)
        {
            var segment = ordered[i];
            var start = (int)(segment.Seq - min);
            var duplicate = 0;
            for (var j = 0; j < segment.Data.Length; j++)
            {
                if (covered[start + j])
                {
                    duplicate++;
                    continue;
                }

                covered[start + j] = true;
                buffer[start + j] = segment.Data[j];
                reassembled++;
            }

            string status;
            if (duplicate == 0)
            {
                status = "新增";
            }
            else if (duplicate == segment.Data.Length)
            {
                status = "重传（整段已接收）";
                overlapCount++;
            }
            else
            {
                status = $"重叠 {duplicate.ToString(CultureInfo.InvariantCulture)} B";
                overlapCount++;
            }

            ordered[i] = segment with { Status = status };
        }

        var gaps = new List<(long Start, int Length)>();
        for (var i = 0; i < covered.Length; i++)
        {
            if (covered[i])
            {
                continue;
            }

            var gapStart = i;
            while (i < covered.Length && !covered[i])
            {
                i++;
            }

            gaps.Add((min + gapStart, i - gapStart));
        }

        var builder = new StringBuilder();
        builder.AppendLine("流重组视图（只读 · 本地计算）");
        builder.Append("分段：").Append(ordered.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" 段 · 去重后 ").Append(reassembled.ToString(CultureInfo.InvariantCulture)).AppendLine(" B");
        for (var i = 0; i < ordered.Count; i++)
        {
            var segment = ordered[i];
            builder.Append("  #").Append((i + 1).ToString(CultureInfo.InvariantCulture))
                .Append(" seq=").Append(segment.Seq.ToString(CultureInfo.InvariantCulture))
                .Append(" len=").Append(segment.Data.Length.ToString(CultureInfo.InvariantCulture))
                .Append(" · ").Append(segment.Status).Append(" · ")
                .Append(PreviewHex(segment.Data, 32));
            if (TryUtf8Text(segment.Data, out var segmentText))
            {
                builder.Append(" \"").Append(PreviewText(segmentText, 40)).Append('"');
            }

            builder.AppendLine();
        }

        if (gaps.Count == 0)
        {
            builder.AppendLine("缺口：无（分段连续）");
        }
        else
        {
            builder.Append("缺口：").Append(gaps.Count.ToString(CultureInfo.InvariantCulture)).Append(" 处 → ");
            builder.AppendJoin("；", gaps.Select(static gap =>
                $"{gap.Start.ToString(CultureInfo.InvariantCulture)}–{(gap.Start + gap.Length - 1).ToString(CultureInfo.InvariantCulture)}（{gap.Length.ToString(CultureInfo.InvariantCulture)} B）"));
            builder.AppendLine();
        }

        builder.Append("重叠/重传：").Append(overlapCount.ToString(CultureInfo.InvariantCulture)).AppendLine(" 处");
        builder.Append("重组结果（").Append(reassembled.ToString(CultureInfo.InvariantCulture)).Append(" B）：")
            .AppendLine(PreviewHex(buffer.AsSpan(0, (int)span), 128));
        var preview = new StringBuilder((int)span);
        for (var i = 0; i < buffer.Length; i++)
        {
            preview.Append(covered[i] ? (buffer[i] is >= 0x20 and <= 0x7e ? (char)buffer[i] : '·') : '?');
        }

        builder.Append("文本预览（缺口显示 ?）：").AppendLine(PreviewText(preview.ToString(), 256));
        return builder.ToString().TrimEnd();
    }

    /// <summary>QUIC 连接 ID 解析：支持「DCID SCID」两段、单个 CID，或带长包头的报文 Hex。</summary>
    internal static string Cid(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先输入连接 ID Hex（或 QUIC 长包头报文 Hex）。");
        }

        var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 2)
        {
            throw new FormatException("输入格式：单个 CID Hex、DCID Hex + SCID Hex，或 QUIC 长包头报文 Hex。");
        }

        var builder = new StringBuilder();
        builder.AppendLine("QUIC 连接 ID 解析（RFC 9000：CID 长度 0–20 B）");
        if (parts.Length == 2)
        {
            var dcid = ParseHex(parts[0]);
            var scid = ParseHex(parts[1]);
            AppendCid(builder, "DCID", dcid);
            AppendCid(builder, "SCID", scid);
            builder.AppendLine("说明：DCID 由接收方选择（对端用来路由到连接），SCID 由发送方选择；方向需结合包方向判断。");
            return builder.ToString().TrimEnd();
        }

        var bytes = ParseHex(parts[0]);
        var maybeVersion = bytes.Length >= 7 ? BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(1, 4)) : 0;
        if (bytes.Length >= 7 && (bytes[0] & 0x80) != 0 && IsKnownQuicVersion(maybeVersion))
        {
            var first = bytes[0];
            var version = maybeVersion;
            var offset = 5;
            var dcidLength = bytes[offset++];
            if (dcidLength > 20)
            {
                throw new FormatException($"长包头声明 DCID 长度 {dcidLength.ToString(CultureInfo.InvariantCulture)} B，超过规范上限 20 B。");
            }

            if (offset + dcidLength > bytes.Length)
            {
                throw new FormatException($"长包头 DCID 声明 {dcidLength.ToString(CultureInfo.InvariantCulture)} B，但剩余仅 {(bytes.Length - offset).ToString(CultureInfo.InvariantCulture)} B。");
            }

            var dcid = bytes.AsSpan(offset, dcidLength).ToArray();
            offset += dcidLength;
            if (offset >= bytes.Length)
            {
                throw new FormatException("长包头在 SCID 长度字段前被截断。");
            }

            var scidLength = bytes[offset++];
            if (scidLength > 20)
            {
                throw new FormatException($"长包头声明 SCID 长度 {scidLength.ToString(CultureInfo.InvariantCulture)} B，超过规范上限 20 B。");
            }

            if (offset + scidLength > bytes.Length)
            {
                throw new FormatException($"长包头 SCID 声明 {scidLength.ToString(CultureInfo.InvariantCulture)} B，但剩余仅 {(bytes.Length - offset).ToString(CultureInfo.InvariantCulture)} B。");
            }

            var scid = bytes.AsSpan(offset, scidLength).ToArray();
            var packetType = (first >> 4) & 0x03;
            var typeName = packetType switch
            {
                0 => "Initial",
                1 => "0-RTT",
                2 => "Handshake",
                _ => "Retry",
            };
            builder.Append("首字节 0x").Append(first.ToString("X2", CultureInfo.InvariantCulture))
                .Append("：长包头（Long Header）· 类型=").Append(typeName)
                .Append(" · 固定位=").Append((first & 0x40) != 0 ? '1' : '0')
                .Append(" · 保留位=").Append(((first & 0x0C) >> 2).ToString(CultureInfo.InvariantCulture)).AppendLine();
            builder.Append("版本：0x").Append(version.ToString("X8", CultureInfo.InvariantCulture)).Append('（').Append(QuicVersionName(version)).AppendLine("）");
            AppendCid(builder, "DCID", dcid);
            AppendCid(builder, "SCID", scid);
            builder.Append("方向提示：").Append(packetType switch
            {
                0 or 1 => "Initial / 0-RTT 由客户端 → 服务端",
                2 => "Handshake 由服务端 → 客户端（也可由客户端发送）",
                _ => "Retry 由服务端 → 客户端",
            }).AppendLine("。");
            return builder.ToString().TrimEnd();
        }

        AppendCid(builder, "CID", bytes);
        builder.AppendLine("说明：输入按单个 CID 解析；若粘贴的是已知版本（v1 / v2 / 草案）的 QUIC 长包头报文 Hex，可拆出类型与 DCID / SCID。");
        return builder.ToString().TrimEnd();
    }

    /// <summary>Protobuf 裸解码：按 wire type 解析字段号、varint / 定长 / 长度分隔与可识别的嵌套消息。</summary>
    internal static string Pb(string text)
    {
        var bytes = ParseHex(text);
        var builder = new StringBuilder();
        builder.AppendLine("Protobuf 裸解码（不依赖 .proto，仅按 wire type 解析）");
        var fieldCount = 0;
        DecodeProtobufRange(bytes, 0, bytes.Length, 1, builder, ref fieldCount);
        builder.Append("字段数：").Append(fieldCount.ToString(CultureInfo.InvariantCulture))
            .Append(" · 输入 ").Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append(" B");
        return builder.ToString().TrimEnd();
    }

    /// <summary>gRPC 帧解析：5 字节前缀（压缩标志 + 大端长度）+ 载荷，支持连续多帧。</summary>
    internal static string Grpc(string text)
    {
        var bytes = ParseHex(text);
        if (bytes.Length < 5)
        {
            throw new FormatException($"gRPC 帧至少 5 B（1 B 压缩标志 + 4 B 大端长度），当前只有 {bytes.Length.ToString(CultureInfo.InvariantCulture)} B。");
        }

        var builder = new StringBuilder();
        builder.AppendLine("gRPC 帧解析（5 B 前缀：1 B 压缩标志 + 4 B 大端长度）");
        var pos = 0;
        var frame = 0;
        var totalPayload = 0;
        while (pos < bytes.Length)
        {
            frame++;
            var frameStart = pos;
            var remaining = bytes.Length - pos;
            if (remaining < 5)
            {
                throw new FormatException($"帧 #{frame.ToString(CultureInfo.InvariantCulture)}（偏移 0x{frameStart.ToString("X2", CultureInfo.InvariantCulture)}）：剩余 {remaining.ToString(CultureInfo.InvariantCulture)} B 不足 5 B 帧头。");
            }

            var flag = bytes[pos];
            if (flag > 1)
            {
                throw new FormatException($"帧 #{frame.ToString(CultureInfo.InvariantCulture)}（偏移 0x{frameStart.ToString("X2", CultureInfo.InvariantCulture)}）：压缩标志只能是 0 或 1，实际 0x{flag.ToString("X2", CultureInfo.InvariantCulture)}。");
            }

            var declared = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(pos + 1, 4));
            pos += 5;
            if (declared > (uint)(bytes.Length - pos))
            {
                throw new FormatException($"帧 #{frame.ToString(CultureInfo.InvariantCulture)}（偏移 0x{frameStart.ToString("X2", CultureInfo.InvariantCulture)}）：声明长度 {declared.ToString(CultureInfo.InvariantCulture)} B，但剩余仅 {(bytes.Length - pos).ToString(CultureInfo.InvariantCulture)} B（被截断）。");
            }

            var payloadLength = (int)declared;
            totalPayload += payloadLength;
            builder.Append("帧 #").Append(frame.ToString(CultureInfo.InvariantCulture))
                .Append(" · 偏移 0x").Append(frameStart.ToString("X2", CultureInfo.InvariantCulture))
                .Append(" · 压缩=").Append(flag == 1 ? "是" : "否")
                .Append(" · 长度=").Append(payloadLength.ToString(CultureInfo.InvariantCulture)).AppendLine(" B");
            if (payloadLength == 0)
            {
                builder.AppendLine("  载荷：（空）");
            }
            else
            {
                var payload = bytes.AsSpan(pos, payloadLength);
                builder.Append("  载荷 Hex：").Append(PreviewHex(payload, 64)).AppendLine();
                if (TryUtf8Text(payload, out var utf8))
                {
                    builder.Append("  载荷文本：").AppendLine(PreviewText(utf8, 128));
                }
                else
                {
                    builder.AppendLine("  载荷文本：（非 UTF-8 文本）");
                }
            }

            pos += payloadLength;
        }

        builder.Append("合计：").Append(frame.ToString(CultureInfo.InvariantCulture))
            .Append(" 帧 · 载荷 ").Append(totalPayload.ToString(CultureInfo.InvariantCulture))
            .Append(" B · 输入 ").Append(bytes.Length.ToString(CultureInfo.InvariantCulture)).Append(" B");
        return builder.ToString().TrimEnd();
    }

    /// <summary>字段偏移表 → 只读解码草稿（Python 风格伪代码，不执行、不加载任何脚本）。</summary>
    internal static string Script(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FormatException("请粘贴字段偏移表，每行：偏移 长度 类型 [名称]（如 0 2 u16 length）。");
        }

        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var fields = new List<DraftField>();
        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
        {
            var line = lines[lineIndex];
            if (line.StartsWith('#'))
            {
                continue;
            }

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (parts.Length < 3)
            {
                throw new FormatException($"第 {lineIndex + 1} 行格式错误：应为「偏移 长度 类型 [名称]」。");
            }

            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var offset) || offset < 0)
            {
                throw new FormatException($"第 {lineIndex + 1} 行的偏移不是非负整数：{parts[0]}。");
            }

            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) || length <= 0)
            {
                throw new FormatException($"第 {lineIndex + 1} 行的长度不是正整数：{parts[1]}。");
            }

            var type = parts[2].ToLowerInvariant();
            if (!DraftTypes.TryGetValue(type, out var expectedLength))
            {
                throw new FormatException($"第 {lineIndex + 1} 行：不支持的字段类型 {parts[2]}（可用：u8 / u16 / u16le / u32 / u32le / u64 / u64le / i16 / i16le / i32 / i32le / ascii / utf8 / bytes）。");
            }

            if (expectedLength != "任意" && expectedLength != length.ToString(CultureInfo.InvariantCulture))
            {
                throw new FormatException($"第 {lineIndex + 1} 行：类型 {type} 的长度必须为 {expectedLength} B，当前 {length.ToString(CultureInfo.InvariantCulture)} B。");
            }

            var name = parts.Length >= 4 ? parts[3] : $"field_{offset.ToString(CultureInfo.InvariantCulture)}";
            if (!IsValidDraftIdentifier(name))
            {
                throw new FormatException($"第 {lineIndex + 1} 行：字段名不是合法标识符：{name}。");
            }

            if (fields.Any(field => string.Equals(field.Name, name, StringComparison.Ordinal)))
            {
                throw new FormatException($"第 {lineIndex + 1} 行：字段名重复：{name}。");
            }

            fields.Add(new DraftField(offset, length, type, name));
        }

        if (fields.Count == 0)
        {
            throw new FormatException("字段偏移表为空：请至少给出一行字段。");
        }

        var ordered = fields.OrderBy(static field => field.Offset).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            var previous = ordered[i - 1];
            var current = ordered[i];
            if (current.Offset < previous.Offset + previous.Length)
            {
                throw new FormatException(
                    $"字段重叠：{previous.Name}（{previous.Offset.ToString(CultureInfo.InvariantCulture)}–{(previous.Offset + previous.Length - 1).ToString(CultureInfo.InvariantCulture)}）与 {current.Name}（{current.Offset.ToString(CultureInfo.InvariantCulture)}–{(current.Offset + current.Length - 1).ToString(CultureInfo.InvariantCulture)}）。");
            }
        }

        var min = ordered[0].Offset;
        var max = ordered[^1].Offset + ordered[^1].Length;
        var coveredBytes = ordered.Sum(static field => field.Length);
        var builder = new StringBuilder();
        builder.AppendLine("# 解码草稿（只读 · 由字段偏移表生成，不执行）");
        builder.Append("# 字段 ").Append(ordered.Count.ToString(CultureInfo.InvariantCulture))
            .Append(" 个 · 覆盖 0x").Append(min.ToString("X2", CultureInfo.InvariantCulture))
            .Append("–0x").Append((max - 1).ToString("X2", CultureInfo.InvariantCulture))
            .Append('（').Append(coveredBytes.ToString(CultureInfo.InvariantCulture)).AppendLine(" B）");
        if (coveredBytes < max - min)
        {
            builder.Append("# 未覆盖区间：");
            var cursor = min;
            foreach (var field in ordered)
            {
                if (field.Offset > cursor)
                {
                    builder.Append("0x").Append(cursor.ToString("X2", CultureInfo.InvariantCulture))
                        .Append("–0x").Append((field.Offset - 1).ToString("X2", CultureInfo.InvariantCulture))
                        .Append('（').Append((field.Offset - cursor).ToString(CultureInfo.InvariantCulture)).Append(" B） ");
                }

                cursor = Math.Max(cursor, field.Offset + field.Length);
            }

            builder.AppendLine();
        }
        else
        {
            builder.AppendLine("# 未覆盖区间：无");
        }

        builder.AppendLine();
        builder.AppendLine("def decode(buf):");
        builder.AppendLine("    \"\"\"按字段偏移表读取；越界由调用方保证。\"\"\"");
        builder.AppendLine("    fields = {}");
        foreach (var field in ordered)
        {
            var end = field.Offset + field.Length;
            builder.Append("    # 0x").Append(field.Offset.ToString("X2", CultureInfo.InvariantCulture))
                .Append("–0x").Append((end - 1).ToString("X2", CultureInfo.InvariantCulture))
                .Append('（').Append(field.Length.ToString(CultureInfo.InvariantCulture)).Append(" B）· ")
                .Append(field.Name).Append(" · ").Append(field.Type).AppendLine();
            builder.Append("    fields[\"").Append(field.Name).Append("\"] = ").AppendLine(DraftExpression(field));
        }

        builder.AppendLine("    return fields");
        return builder.ToString().TrimEnd();
    }

    private static byte[] BuildDnsQuery(string domain, ushort queryType)
    {
        if (domain.Length > 253)
        {
            throw new FormatException($"域名长度 {domain.Length.ToString(CultureInfo.InvariantCulture)} 超过 DNS 上限 253 个字符。");
        }

        var labels = domain.Split('.');
        var builder = new List<byte>(domain.Length + 16)
        {
            0x00, 0x00, // ID = 0（DoH 推荐便于缓存）
            0x01, 0x00, // 标准查询，递归期望
            0x00, 0x01, // QDCOUNT = 1
            0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        };
        foreach (var label in labels)
        {
            if (label.Length == 0)
            {
                throw new FormatException("域名包含空标签（连续的点）。");
            }

            if (label.Length > 63)
            {
                throw new FormatException($"域名标签「{label}」长度 {label.Length.ToString(CultureInfo.InvariantCulture)} 超过 63 个字符上限。");
            }

            foreach (var c in label)
            {
                if (c > 0x7f)
                {
                    throw new FormatException($"域名含非 ASCII 字符：'{c}'（请使用 Punycode，如 xn--…）。");
                }

                if (!char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_'))
                {
                    throw new FormatException($"域名标签「{label}」含非法字符：'{c}'。");
                }
            }

            builder.Add((byte)label.Length);
            foreach (var c in label)
            {
                builder.Add((byte)c);
            }
        }

        builder.Add(0x00);
        builder.Add((byte)(queryType >> 8));
        builder.Add((byte)(queryType & 0xFF));
        builder.Add(0x00);
        builder.Add(0x01);
        return [.. builder];
    }

    private static void AppendCid(StringBuilder builder, string label, byte[] cid)
    {
        if (cid.Length > 20)
        {
            throw new FormatException($"{label} 长度 {cid.Length.ToString(CultureInfo.InvariantCulture)} B 超过 QUIC 规范上限 20 B。");
        }

        builder.Append(label).Append("：长度 ").Append(cid.Length.ToString(CultureInfo.InvariantCulture)).Append(" B");
        if (cid.Length == 0)
        {
            builder.AppendLine(" · （空连接 ID）");
            return;
        }

        builder.Append(" · ").Append(ToHex(cid))
            .Append(" · Base64URL=").Append(Convert.ToBase64String(cid).TrimEnd('=').Replace('+', '-').Replace('/', '_'))
            .AppendLine();
    }

    private static bool IsKnownQuicVersion(uint version) =>
        version is 0x00000001 or 0x6b3343cf or 0 || (version & 0xFFFFFF00) == 0xff000000;

    private static string QuicVersionName(uint version) => version switch
    {
        0x00000001 => "QUIC v1（RFC 9000）",
        0x6b3343cf => "QUIC v2（RFC 9369）",
        0x00000000 => "版本协商（Version Negotiation）",
        _ when (version & 0xFFFFFF00) == 0xff000000 => $"IETF 草案（draft-{(version & 0xFF).ToString(CultureInfo.InvariantCulture)}）",
        _ => "未收录版本（GREASE 或私有版本）",
    };

    private static void DecodeProtobufRange(byte[] data, int start, int end, int depth, StringBuilder builder, ref int fieldCount)
    {
        var pos = start;
        var indent = new string(' ', (depth - 1) * 2);
        while (pos < end)
        {
            var tagStart = pos;
            var tag = ReadVarint(data, ref pos, end, "字段标签");
            var fieldNumber = tag >> 3;
            var wireType = (int)(tag & 7);
            if (fieldNumber == 0)
            {
                throw new FormatException($"偏移 0x{tagStart.ToString("X2", CultureInfo.InvariantCulture)}：字段号 0 非法（tag=0x{tag.ToString("X", CultureInfo.InvariantCulture)}）。");
            }

            var fieldLabel = fieldNumber.ToString(CultureInfo.InvariantCulture);
            var offsetLabel = tagStart.ToString("X2", CultureInfo.InvariantCulture);
            switch (wireType)
            {
                case 0:
                    var value = ReadVarint(data, ref pos, end, $"字段 #{fieldLabel} 的 varint");
                    builder.Append(indent).Append("字段 #").Append(fieldLabel)
                        .Append(" · 偏移 0x").Append(offsetLabel)
                        .Append(" · varint · 值 ").AppendLine(value.ToString(CultureInfo.InvariantCulture));
                    break;
                case 1:
                    if (end - pos < 8)
                    {
                        throw new FormatException($"偏移 0x{pos.ToString("X2", CultureInfo.InvariantCulture)}：字段 #{fieldLabel} 的 64 位定长值不足 8 B（剩余 {(end - pos).ToString(CultureInfo.InvariantCulture)} B）。");
                    }

                    var fixed64 = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan(pos, 8));
                    builder.Append(indent).Append("字段 #").Append(fieldLabel)
                        .Append(" · 偏移 0x").Append(offsetLabel)
                        .Append(" · fixed64 · 值 0x").Append(fixed64.ToString("X16", CultureInfo.InvariantCulture))
                        .Append('（').Append(fixed64.ToString(CultureInfo.InvariantCulture)).AppendLine("）");
                    pos += 8;
                    break;
                case 2:
                    var declared = ReadVarint(data, ref pos, end, $"字段 #{fieldLabel} 的长度");
                    if (declared > (ulong)(end - pos))
                    {
                        throw new FormatException($"偏移 0x{pos.ToString("X2", CultureInfo.InvariantCulture)}：字段 #{fieldLabel} 声明长度 {declared.ToString(CultureInfo.InvariantCulture)} B，超过剩余 {(end - pos).ToString(CultureInfo.InvariantCulture)} B。");
                    }

                    var payloadLength = (int)declared;
                    var payloadStart = pos;
                    builder.Append(indent).Append("字段 #").Append(fieldLabel)
                        .Append(" · 偏移 0x").Append(offsetLabel)
                        .Append(" · length-delimited · ").Append(payloadLength.ToString(CultureInfo.InvariantCulture)).Append(" B");
                    var nested = depth < 3 && payloadLength >= 2
                        ? TryDecodeNested(data, payloadStart, payloadLength, depth + 1)
                        : null;
                    if (nested is not null)
                    {
                        builder.AppendLine(" · 嵌套消息：");
                        builder.Append(nested);
                    }
                    else
                    {
                        var payload = data.AsSpan(payloadStart, payloadLength);
                        if (TryUtf8Text(payload, out var text))
                        {
                            builder.Append(" · 文本 \"").Append(PreviewText(text, 64)).AppendLine("\"");
                        }
                        else
                        {
                            builder.Append(" · Hex ").AppendLine(PreviewHex(payload, 64));
                        }
                    }

                    pos += payloadLength;
                    break;
                case 5:
                    if (end - pos < 4)
                    {
                        throw new FormatException($"偏移 0x{pos.ToString("X2", CultureInfo.InvariantCulture)}：字段 #{fieldLabel} 的 32 位定长值不足 4 B（剩余 {(end - pos).ToString(CultureInfo.InvariantCulture)} B）。");
                    }

                    var fixed32 = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(pos, 4));
                    builder.Append(indent).Append("字段 #").Append(fieldLabel)
                        .Append(" · 偏移 0x").Append(offsetLabel)
                        .Append(" · fixed32 · 值 0x").Append(fixed32.ToString("X8", CultureInfo.InvariantCulture))
                        .Append('（').Append(fixed32.ToString(CultureInfo.InvariantCulture)).AppendLine("）");
                    pos += 4;
                    break;
                case 3:
                case 4:
                    throw new FormatException($"偏移 0x{offsetLabel}：字段 #{fieldLabel} 使用已废弃的组类型（wire type {wireType.ToString(CultureInfo.InvariantCulture)}），本工具不解析。");
                default:
                    throw new FormatException($"偏移 0x{offsetLabel}：字段 #{fieldLabel} 的 wire type {wireType.ToString(CultureInfo.InvariantCulture)} 非法。");
            }

            fieldCount++;
        }
    }

    private static string? TryDecodeNested(byte[] data, int start, int length, int depth)
    {
        var nested = new StringBuilder();
        var count = 0;
        try
        {
            DecodeProtobufRange(data, start, start + length, depth, nested, ref count);
        }
        catch (FormatException)
        {
            return null;
        }

        return count > 0 ? nested.ToString() : null;
    }

    private static ulong ReadVarint(byte[] data, ref int pos, int end, string what)
    {
        ulong result = 0;
        var start = pos;
        var count = 0;
        while (true)
        {
            if (pos >= end)
            {
                throw new FormatException($"偏移 0x{start.ToString("X2", CultureInfo.InvariantCulture)}：{what} 的 varint 在输入末尾被截断。");
            }

            var b = data[pos++];
            count++;
            if (count > 10)
            {
                throw new FormatException($"偏移 0x{start.ToString("X2", CultureInfo.InvariantCulture)}：{what} 的 varint 超过 10 B 上限。");
            }

            result |= (ulong)(b & 0x7F) << (7 * (count - 1));
            if ((b & 0x80) == 0)
            {
                return result;
            }
        }
    }

    private static string DraftExpression(DraftField field)
    {
        var start = field.Offset.ToString(CultureInfo.InvariantCulture);
        var end = (field.Offset + field.Length).ToString(CultureInfo.InvariantCulture);
        return field.Type switch
        {
            "u8" => $"buf[{start}]",
            "u16" => $"int.from_bytes(buf[{start}:{end}], \"big\")",
            "u16le" => $"int.from_bytes(buf[{start}:{end}], \"little\")",
            "u32" => $"int.from_bytes(buf[{start}:{end}], \"big\")",
            "u32le" => $"int.from_bytes(buf[{start}:{end}], \"little\")",
            "u64" => $"int.from_bytes(buf[{start}:{end}], \"big\")",
            "u64le" => $"int.from_bytes(buf[{start}:{end}], \"little\")",
            "i16" => $"int.from_bytes(buf[{start}:{end}], \"big\", signed=True)",
            "i16le" => $"int.from_bytes(buf[{start}:{end}], \"little\", signed=True)",
            "i32" => $"int.from_bytes(buf[{start}:{end}], \"big\", signed=True)",
            "i32le" => $"int.from_bytes(buf[{start}:{end}], \"little\", signed=True)",
            "ascii" => $"buf[{start}:{end}].decode(\"ascii\", errors=\"replace\")",
            "utf8" => $"buf[{start}:{end}].decode(\"utf-8\", errors=\"replace\")",
            _ => $"buf[{start}:{end}].hex()",
        };
    }

    private static bool IsValidDraftIdentifier(string name)
    {
        if (name.Length == 0 || (!char.IsAsciiLetter(name[0]) && name[0] != '_'))
        {
            return false;
        }

        return name.All(static c => char.IsAsciiLetterOrDigit(c) || c == '_');
    }

    private static string PreviewHex(ReadOnlySpan<byte> bytes, int maxBytes)
    {
        if (bytes.Length <= maxBytes)
        {
            return ToHex(bytes);
        }

        return $"{ToHex(bytes[..maxBytes])} …（共 {bytes.Length.ToString(CultureInfo.InvariantCulture)} B）";
    }

    private static string PreviewText(string text, int maxChars) =>
        text.Length <= maxChars ? text : string.Concat(text.AsSpan(0, maxChars), "…");

    private static bool TryUtf8Text(ReadOnlySpan<byte> bytes, out string text)
    {
        try
        {
            var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
            text = strict.GetString(bytes);
            return text.Length > 0 && text.All(static c => c >= ' ' || c is '\t' or '\r' or '\n');
        }
        catch (DecoderFallbackException)
        {
            text = string.Empty;
            return false;
        }
    }

    private sealed record StreamSegment(long Seq, byte[] Data)
    {
        public string Status { get; init; } = "新增";
    }

    private sealed record DraftField(int Offset, int Length, string Type, string Name);
}

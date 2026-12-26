namespace NetLens.Services.Toolbox;

using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;

/// <summary>协议工具箱：HTTP / WebSocket / JSON-RPC 类工具（JWT、Cookie、curl、HTTP/2 帧、WS 帧、掩码还原、JSON-RPC）。</summary>
public static partial class ProtocolToolbox
{
    private static readonly Dictionary<byte, string> Http2FrameTypes = new()
    {
        [0] = "DATA",
        [1] = "HEADERS",
        [2] = "PRIORITY",
        [3] = "RST_STREAM",
        [4] = "SETTINGS",
        [5] = "PUSH_PROMISE",
        [6] = "PING",
        [7] = "GOAWAY",
        [8] = "WINDOW_UPDATE",
        [9] = "CONTINUATION",
    };

    private static readonly Dictionary<int, string> Http2ErrorCodes = new()
    {
        [0] = "NO_ERROR",
        [1] = "PROTOCOL_ERROR",
        [2] = "INTERNAL_ERROR",
        [3] = "FLOW_CONTROL_ERROR",
        [4] = "SETTINGS_TIMEOUT",
        [5] = "STREAM_CLOSED",
        [6] = "FRAME_SIZE_ERROR",
        [7] = "REFUSED_STREAM",
        [8] = "CANCEL",
        [9] = "COMPRESSION_ERROR",
        [10] = "CONNECT_ERROR",
        [11] = "ENHANCE_YOUR_CALM",
        [12] = "INADEQUATE_SECURITY",
        [13] = "HTTP_1_1_REQUIRED",
    };

    private static readonly Dictionary<int, string> Http2SettingNames = new()
    {
        [1] = "HEADER_TABLE_SIZE",
        [2] = "ENABLE_PUSH",
        [3] = "MAX_CONCURRENT_STREAMS",
        [4] = "INITIAL_WINDOW_SIZE",
        [5] = "MAX_FRAME_SIZE",
        [6] = "MAX_HEADER_LIST_SIZE",
        [8] = "ENABLE_CONNECT_PROTOCOL",
        [9] = "NO_RFC7540_PRIORITIES",
    };

    private static readonly string[] SensitiveHeaders = ["authorization", "proxy-authorization", "cookie", "set-cookie", "x-api-key"];

    /// <summary>JWT 解码：解出 header / payload（不校验签名）。</summary>
    internal static string Jwt(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先粘贴 JWT（header.payload.signature）。");
        }

        var parts = text.Split('.');
        if (parts.Length == 5)
        {
            throw new FormatException("这看起来是 JWE（5 段加密令牌），本地工具只解 JWS（3 段 header.payload.signature）。");
        }

        if (parts.Length != 3)
        {
            throw new FormatException($"JWT 应为 3 段（header.payload.signature），当前 {parts.Length} 段。");
        }

        var headerJson = DecodeJwtPart(parts[0], "Header");
        var payloadJson = DecodeJwtPart(parts[1], "Payload");
        var signatureLength = DecodeJwtBase64Url(parts[2], "签名").Length;

        string? algorithm = null;
        using (var header = JsonDocument.Parse(headerJson))
        {
            if (header.RootElement.ValueKind == JsonValueKind.Object
                && header.RootElement.TryGetProperty("alg", out var alg)
                && alg.ValueKind == JsonValueKind.String)
            {
                algorithm = alg.GetString();
            }
        }

        var builder = new StringBuilder();
        builder.AppendLine("Header：").AppendLine(headerJson);
        builder.AppendLine("Payload：").AppendLine(payloadJson);
        builder.Append("签名：").Append(signatureLength.ToString(CultureInfo.InvariantCulture)).AppendLine(" B（仅展示长度，本地不验签）");
        if (string.Equals(algorithm, "none", StringComparison.OrdinalIgnoreCase))
        {
            builder.AppendLine("提示：alg=none 表示未签名，任何人都可伪造，不可作为身份凭据。");
        }
        else if (algorithm is null)
        {
            builder.AppendLine("提示：Header 未声明 alg，无法判断签名算法。");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>Cookie 解析：Cookie 头拆键值；Set-Cookie 拆属性（Path / Domain / HttpOnly 等）。</summary>
    internal static string Cookie(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先粘贴 Cookie 或 Set-Cookie 内容（如 sid=abc; theme=dark）。");
        }

        var isSetCookie = text.StartsWith("Set-Cookie:", StringComparison.OrdinalIgnoreCase)
            || text.Contains("; HttpOnly", StringComparison.OrdinalIgnoreCase)
            || text.Contains("; Secure", StringComparison.OrdinalIgnoreCase)
            || text.Contains("; Path=", StringComparison.OrdinalIgnoreCase)
            || text.Contains("; Domain=", StringComparison.OrdinalIgnoreCase)
            || text.Contains("; Max-Age=", StringComparison.OrdinalIgnoreCase)
            || text.Contains("; Expires=", StringComparison.OrdinalIgnoreCase)
            || text.Contains("; SameSite=", StringComparison.OrdinalIgnoreCase);
        if (isSetCookie && text.StartsWith("Set-Cookie:", StringComparison.OrdinalIgnoreCase))
        {
            text = text["Set-Cookie:".Length..].Trim();
        }

        var segments = text.Split(';');
        if (!isSetCookie)
        {
            var pairs = new List<(string Name, string Value)>();
            foreach (var segment in segments)
            {
                var item = segment.Trim();
                if (item.Length == 0)
                {
                    continue;
                }

                var equals = item.IndexOf('=', StringComparison.Ordinal);
                if (equals <= 0)
                {
                    throw new FormatException($"第 {pairs.Count + 1} 项不是 name=value：{item}。");
                }

                pairs.Add((item[..equals].Trim(), item[(equals + 1)..].Trim()));
            }

            if (pairs.Count == 0)
            {
                throw new FormatException("没有解析到任何 Cookie 键值。");
            }

            var cookieBuilder = new StringBuilder();
            cookieBuilder.Append("Cookie（").Append(pairs.Count.ToString(CultureInfo.InvariantCulture)).AppendLine(" 项）：");
            for (var i = 0; i < pairs.Count; i++)
            {
                cookieBuilder.Append("  ").Append(i + 1).Append(". ").Append(pairs[i].Name).Append(" = ").AppendLine(pairs[i].Value);
            }

            return cookieBuilder.ToString().TrimEnd();
        }

        var first = segments[0].Trim();
        var firstEquals = first.IndexOf('=', StringComparison.Ordinal);
        if (firstEquals <= 0)
        {
            throw new FormatException($"Set-Cookie 缺少 name=value：{first}。");
        }

        var name = first[..firstEquals].Trim();
        var value = first[(firstEquals + 1)..].Trim();
        var builder = new StringBuilder();
        builder.Append("Set-Cookie：").Append(name).Append('=').AppendLine(value);
        builder.AppendLine("属性：");
        var attributeCount = 0;
        for (var i = 1; i < segments.Length; i++)
        {
            var item = segments[i].Trim();
            if (item.Length == 0)
            {
                continue;
            }

            attributeCount++;
            var equals = item.IndexOf('=', StringComparison.Ordinal);
            if (equals < 0)
            {
                var flag = item.ToLowerInvariant() switch
                {
                    "httponly" => "HttpOnly（禁止脚本读取）",
                    "secure" => "Secure（仅 HTTPS 发送）",
                    "partitioned" => "Partitioned（分区存储，CHIPS）",
                    _ => item + "（未知标志属性）",
                };
                builder.Append("  ").AppendLine(flag);
                continue;
            }

            var attrName = item[..equals].Trim();
            var attrValue = item[(equals + 1)..].Trim();
            var note = attrName.ToLowerInvariant() switch
            {
                "path" => "（作用路径）",
                "domain" => "（作用域，可被发送到子域）",
                "expires" => "（绝对过期时间）",
                "max-age" => "（相对过期秒数）",
                "samesite" => "（跨站请求限制）",
                "priority" => "（缓存优先级）",
                _ => "（其他属性）",
            };
            builder.Append("  ").Append(attrName).Append(" = ").Append(attrValue).AppendLine(note);
        }

        if (attributeCount == 0)
        {
            builder.AppendLine("  （无属性）");
        }

        if (name.StartsWith("__Host-", StringComparison.Ordinal))
        {
            builder.AppendLine("提示：__Host- 前缀要求 Secure、Path=/ 且不得设置 Domain。");
        }
        else if (name.StartsWith("__Secure-", StringComparison.Ordinal))
        {
            builder.AppendLine("提示：__Secure- 前缀要求 Secure 属性。");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>HTTP 请求报文转 curl：脱敏 Authorization / Cookie 等敏感头。</summary>
    internal static string Curl(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先粘贴 HTTP 请求报文（首行如 GET /path HTTP/1.1）。");
        }

        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var separator = normalized.IndexOf("\n\n", StringComparison.Ordinal);
        var head = separator >= 0 ? normalized[..separator] : normalized;
        var body = separator >= 0 ? normalized[(separator + 2)..] : string.Empty;
        var lines = head.Split('\n');
        var requestParts = lines[0].Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (requestParts.Length != 3 || !requestParts[2].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
        {
            throw new FormatException("首行应为「方法 路径 HTTP/1.1」（如 GET /index.html HTTP/1.1）。");
        }

        var method = requestParts[0].ToUpperInvariant();
        var target = requestParts[1];
        var headers = new List<(string Name, string Value)>();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0)
            {
                continue;
            }

            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0)
            {
                throw new FormatException($"请求头格式非法（缺少冒号）：{line}。");
            }

            headers.Add((line[..colon].Trim(), line[(colon + 1)..].Trim()));
        }

        string url;
        if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = target;
        }
        else
        {
            var host = headers.FirstOrDefault(header => string.Equals(header.Name, "Host", StringComparison.OrdinalIgnoreCase)).Value;
            if (string.IsNullOrWhiteSpace(host))
            {
                throw new FormatException("缺少 Host 头，无法拼出完整 URL。");
            }

            url = "http://" + host + (target.StartsWith('/') ? target : "/" + target);
        }

        var redacted = new List<string>();
        var builder = new StringBuilder();
        builder.Append("curl -X ").Append(method).Append(" '").Append(EscapeSingleQuotes(url)).Append('\'');
        foreach (var (name, value) in headers)
        {
            if (string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var sensitive = SensitiveHeaders.Contains(name.ToLowerInvariant());
            if (sensitive)
            {
                redacted.Add(name);
            }

            var shown = sensitive ? "<已脱敏>" : value;
            builder.Append(" \\\n  -H '").Append(EscapeSingleQuotes(name)).Append(": ").Append(EscapeSingleQuotes(shown)).Append('\'');
        }

        if (body.Length > 0)
        {
            builder.Append(" \\\n  --data-raw '").Append(EscapeSingleQuotes(body)).Append('\'');
        }

        builder.AppendLine();
        builder.AppendLine();
        builder.Append("说明：默认按 http:// 拼 URL（HTTPS 请把 http:// 改为 https://）；Host 与 Content-Length 已省略，curl 自动生成。");
        if (redacted.Count > 0)
        {
            builder.Append("\n已脱敏的请求头：").Append(string.Join("、", redacted)).Append("（原值未输出，请按需替换）。");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>HTTP/2 帧解析：9 B 帧头（长度 / 类型 / 标志 / 流 ID）+ 常见帧体字段。</summary>
    internal static string Http2Frame(string text)
    {
        var bytes = ParseHex(text);
        if (bytes.Length < 9)
        {
            throw new FormatException($"HTTP/2 帧头固定 9 B，当前只有 {bytes.Length} B。");
        }

        var length = (bytes[0] << 16) | (bytes[1] << 8) | bytes[2];
        var type = bytes[3];
        var flags = bytes[4];
        var streamRaw = BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(5));
        var reserved = (streamRaw & 0x80000000u) != 0;
        var streamId = streamRaw & 0x7FFFFFFFu;
        var payload = bytes.AsSpan(9);
        var available = Math.Min(length, payload.Length);
        var frameTypeName = Http2FrameTypes.TryGetValue(type, out var typeName) ? typeName : "未知类型";

        var builder = new StringBuilder();
        builder.Append("长度：").Append(length.ToString(CultureInfo.InvariantCulture)).AppendLine(" B");
        builder.Append("类型：0x").Append(type.ToString("X2", CultureInfo.InvariantCulture)).Append(" → ").AppendLine(frameTypeName);
        builder.Append("标志：0x").Append(flags.ToString("X2", CultureInfo.InvariantCulture)).Append(" → ").AppendLine(FormatHttp2Flags(type, flags));
        builder.Append("保留位 R：").AppendLine(reserved ? "1（非法，必须为 0）" : "0");
        builder.Append("流 ID：").Append(streamId.ToString(CultureInfo.InvariantCulture)).AppendLine(streamId == 0
            ? "（连接级帧）"
            : (streamId % 2 == 1 ? "（客户端发起）" : "（服务器发起）"));

        if (available > 0)
        {
            AppendHttp2FrameBody(builder, type, flags, payload[..available]);
        }

        if (payload.Length < length)
        {
            builder.Append("（输入被截断：声明 ").Append(length).Append(" B，实际 ").Append(payload.Length).AppendLine(" B）");
        }
        else if (payload.Length > length)
        {
            builder.Append("（输入多出 ").Append(payload.Length - length).AppendLine(" B，已忽略）");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>WebSocket 帧解析：FIN / RSV / opcode / MASK / 长度 / 掩码键 / 载荷（自动解掩码）。</summary>
    internal static string WsFrame(string text)
    {
        var bytes = ParseHex(text);
        if (bytes.Length < 2)
        {
            throw new FormatException($"WebSocket 帧至少 2 B（FIN/opcode + MASK/长度），当前只有 {bytes.Length} B。");
        }

        var first = bytes[0];
        var second = bytes[1];
        var fin = (first & 0x80) != 0;
        var rsv1 = (first & 0x40) != 0;
        var rsv2 = (first & 0x20) != 0;
        var rsv3 = (first & 0x10) != 0;
        var opcode = first & 0x0F;
        var masked = (second & 0x80) != 0;
        var lengthField = second & 0x7F;
        var pos = 2;
        ulong payloadLength;
        if (lengthField == 126)
        {
            if (pos + 2 > bytes.Length)
            {
                throw new FormatException("WS 帧被截断：16 位扩展长度不完整。");
            }

            payloadLength = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(pos));
            pos += 2;
        }
        else if (lengthField == 127)
        {
            if (pos + 8 > bytes.Length)
            {
                throw new FormatException("WS 帧被截断：64 位扩展长度不完整。");
            }

            payloadLength = BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(pos));
            if ((payloadLength & 0x8000_0000_0000_0000UL) != 0)
            {
                throw new FormatException("WS 帧 64 位长度的最高位必须为 0（RFC 6455 §5.2）。");
            }

            pos += 8;
        }
        else
        {
            payloadLength = (ulong)lengthField;
        }

        byte[]? mask = null;
        if (masked)
        {
            if (pos + 4 > bytes.Length)
            {
                throw new FormatException("WS 帧被截断：MASK=1 但掩码键不足 4 B。");
            }

            mask = bytes[pos..(pos + 4)];
            pos += 4;
        }

        var available = Math.Min((long)payloadLength, bytes.Length - pos);
        var payload = bytes.AsSpan(pos, (int)available);
        var unmasked = new byte[payload.Length];
        payload.CopyTo(unmasked);
        if (mask is not null)
        {
            for (var i = 0; i < unmasked.Length; i++)
            {
                unmasked[i] ^= mask[i % 4];
            }
        }

        var builder = new StringBuilder();
        builder.Append("FIN：").Append(fin ? "1（最终帧）" : "0（后续还有分片帧）").AppendLine();
        builder.Append("RSV1/2/3：").Append(rsv1 ? '1' : '0').Append('/').Append(rsv2 ? '1' : '0').Append('/').Append(rsv3 ? '1' : '0')
            .AppendLine("（未协商扩展时应全为 0）");
        builder.Append("Opcode：0x").Append(opcode.ToString("X1", CultureInfo.InvariantCulture)).Append(" → ").AppendLine(WsOpcodeName(opcode));
        builder.Append("MASK：").Append(masked ? "1（客户端→服务端必须掩码）" : "0（服务端→客户端不得掩码）").AppendLine();
        builder.Append("长度字段：").Append(lengthField == 126 ? "126（后接 16 位长度）" : lengthField == 127 ? "127（后接 64 位长度）" : $"{lengthField}（7 位内联）")
            .Append(" → 载荷长度 ").Append(payloadLength.ToString(CultureInfo.InvariantCulture)).AppendLine(" B");
        builder.Append("掩码键：").AppendLine(mask is null ? "（无，未掩码）" : ToHex(mask));
        if (unmasked.Length > 0)
        {
            builder.Append(mask is null ? "载荷：" : "载荷（已解掩码）：").Append(ToHex(unmasked)).AppendLine();
            if (opcode is 1 or 0)
            {
                builder.Append("文本：").AppendLine(ReadableText(unmasked));
            }
        }
        else
        {
            builder.AppendLine("载荷：（空）");
        }

        if ((ulong)available < payloadLength)
        {
            builder.Append("（输入被截断：声明 ").Append(payloadLength.ToString(CultureInfo.InvariantCulture)).Append(" B，实际 ")
                .Append(unmasked.Length.ToString(CultureInfo.InvariantCulture)).AppendLine(" B）");
        }

        if (opcode >= 8 && payloadLength > 125)
        {
            builder.AppendLine("（非法：控制帧载荷不得超过 125 B）");
        }

        return builder.ToString().TrimEnd();
    }

    /// <summary>WebSocket 掩码还原：前 4 B 为掩码键，其余为载荷，输出还原后的 Hex 与文本。</summary>
    internal static string WsMask(string text)
    {
        var bytes = ParseHex(text);
        if (bytes.Length < 5)
        {
            throw new FormatException($"掩码还原至少需要 5 B（4 B 掩码 + 1 B 以上载荷），当前只有 {bytes.Length} B。");
        }

        var mask = bytes.AsSpan(0, 4);
        var payload = bytes.AsSpan(4);
        var output = new byte[payload.Length];
        for (var i = 0; i < output.Length; i++)
        {
            output[i] = (byte)(payload[i] ^ mask[i % 4]);
        }

        var builder = new StringBuilder();
        builder.Append("掩码：").AppendLine(ToHex(mask));
        builder.Append("载荷：").Append(ToHex(payload)).Append('（').Append(payload.Length.ToString(CultureInfo.InvariantCulture)).AppendLine(" B）");
        builder.Append("还原后 Hex：").AppendLine(ToHex(output));
        builder.Append("还原后文本：").AppendLine(ReadableText(output));
        return builder.ToString().TrimEnd();
    }

    /// <summary>JSON-RPC 2.0 报文校验：判断请求 / 通知 / 响应并检查必填字段。</summary>
    internal static string JsonRpc(string text)
    {
        if (text.Length == 0)
        {
            throw new FormatException("请先粘贴 JSON-RPC 报文（JSON）。");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"JSON 解析失败：{ex.Message}");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return "结论：无效\n原因：\n  - 顶层必须是 JSON 对象。";
            }

            var reasons = new List<string>();
            if (!root.TryGetProperty("jsonrpc", out var version) || version.ValueKind != JsonValueKind.String || version.GetString() != "2.0")
            {
                reasons.Add("缺少 \"jsonrpc\": \"2.0\"（或值不是字符串 \"2.0\"）。");
            }

            var hasMethod = root.TryGetProperty("method", out var method);
            var hasId = root.TryGetProperty("id", out var id);
            var hasResult = root.TryGetProperty("result", out _);
            var hasError = root.TryGetProperty("error", out var error);

            var builder = new StringBuilder();
            if (hasMethod)
            {
                if (method.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(method.GetString()))
                {
                    reasons.Add("method 必须是非空字符串。");
                }

                if (hasResult || hasError)
                {
                    reasons.Add("请求 / 通知不应包含 result 或 error。");
                }

                if (hasId && !IsValidJsonRpcId(id))
                {
                    reasons.Add("id 只能是字符串、数字或 null。");
                }

                var hasParams = root.TryGetProperty("params", out var parameters);
                if (hasParams && parameters.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array))
                {
                    reasons.Add("params 必须是对象或数组（也可以省略）。");
                }

                if (reasons.Count == 0)
                {
                    builder.Append("结论：有效（JSON-RPC 2.0 ").Append(hasId ? "请求）" : "通知）").AppendLine();
                    builder.Append("类型：").AppendLine(hasId ? "请求（Request，期望响应）" : "通知（Notification，不期望响应）");
                    builder.Append("方法：").AppendLine(method.GetString()!);
                    if (hasId)
                    {
                        builder.Append("ID：").AppendLine(DescribeJsonRpcId(id));
                    }

                    builder.Append("参数：").AppendLine(!hasParams
                        ? "（省略）"
                        : parameters.ValueKind == JsonValueKind.Array
                            ? $"数组（{parameters.GetArrayLength().ToString(CultureInfo.InvariantCulture)} 项）"
                            : $"对象（{parameters.EnumerateObject().Count().ToString(CultureInfo.InvariantCulture)} 个成员）");
                }
            }
            else
            {
                if (!hasId)
                {
                    reasons.Add("既没有 method（请求 / 通知），也没有 id（响应），无法判定报文类型。");
                }
                else if (!IsValidJsonRpcId(id))
                {
                    reasons.Add("id 只能是字符串、数字或 null。");
                }

                if (hasResult == hasError)
                {
                    reasons.Add("响应必须且只能包含 result 或 error 之一。");
                }

                if (hasError)
                {
                    if (error.ValueKind != JsonValueKind.Object)
                    {
                        reasons.Add("error 必须是对象（含 code 与 message）。");
                    }
                    else
                    {
                        if (!error.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out _))
                        {
                            reasons.Add("error.code 必须是整数。");
                        }

                        if (!error.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.String)
                        {
                            reasons.Add("error.message 必须是字符串。");
                        }
                    }
                }

                if (reasons.Count == 0)
                {
                    builder.AppendLine("结论：有效（JSON-RPC 2.0 响应）");
                    builder.Append("类型：").AppendLine(hasError ? "错误响应（Error Response）" : "成功响应（Result Response）");
                    builder.Append("ID：").AppendLine(DescribeJsonRpcId(id));
                    if (hasError)
                    {
                        builder.Append("错误码：").Append(error.GetProperty("code").GetInt32().ToString(CultureInfo.InvariantCulture)).AppendLine();
                        builder.Append("错误信息：").AppendLine(error.GetProperty("message").GetString());
                    }
                    else
                    {
                        builder.Append("结果类型：").AppendLine(DescribeJsonKind(root.GetProperty("result")));
                    }
                }
            }

            if (reasons.Count > 0)
            {
                builder.Clear();
                builder.AppendLine("结论：无效");
                builder.AppendLine("原因：");
                foreach (var reason in reasons)
                {
                    builder.Append("  - ").AppendLine(reason);
                }
            }

            return builder.ToString().TrimEnd();
        }
    }

    private static string DecodeJwtPart(string part, string partName)
    {
        var bytes = DecodeJwtBase64Url(part, partName);
        try
        {
            using var document = JsonDocument.Parse(bytes);
            return JsonSerializer.Serialize(document.RootElement, IndentedJson);
        }
        catch (JsonException ex)
        {
            throw new FormatException($"{partName} 不是合法的 JSON：{ex.Message}");
        }
    }

    private static byte[] DecodeJwtBase64Url(string part, string partName)
    {
        var normalized = part.Replace('-', '+').Replace('_', '/');
        var remainder = normalized.Length % 4;
        if (remainder == 1)
        {
            throw new FormatException($"{partName} 不是有效的 Base64URL 编码（长度非法）。");
        }

        if (remainder > 0)
        {
            normalized = normalized.PadRight(normalized.Length + (4 - remainder), '=');
        }

        try
        {
            return Convert.FromBase64String(normalized);
        }
        catch (FormatException)
        {
            throw new FormatException($"{partName} 不是有效的 Base64URL 编码。");
        }
    }

    private static string EscapeSingleQuotes(string text) => text.Replace("'", "'\\''", StringComparison.Ordinal);

    private static string FormatHttp2Flags(byte type, byte flags)
    {
        if (flags == 0)
        {
            return "（无）";
        }

        var known = type switch
        {
            0 => new (byte, string)[] { (0x1, "END_STREAM"), (0x8, "PADDED") },
            1 => new (byte, string)[] { (0x1, "END_STREAM"), (0x4, "END_HEADERS"), (0x8, "PADDED"), (0x20, "PRIORITY") },
            2 => Array.Empty<(byte, string)>(),
            3 => Array.Empty<(byte, string)>(),
            4 => new (byte, string)[] { (0x1, "ACK") },
            5 => new (byte, string)[] { (0x4, "END_HEADERS"), (0x8, "PADDED") },
            6 => new (byte, string)[] { (0x1, "ACK") },
            7 => Array.Empty<(byte, string)>(),
            8 => Array.Empty<(byte, string)>(),
            9 => new (byte, string)[] { (0x4, "END_HEADERS") },
            _ => Array.Empty<(byte, string)>(),
        };
        var names = known.Where(flag => (flags & flag.Item1) != 0).Select(flag => flag.Item2).ToList();
        var knownMask = known.Aggregate((byte)0, (mask, flag) => (byte)(mask | flag.Item1));
        var unknown = flags & ~knownMask;
        if (unknown != 0)
        {
            names.Add("未定义位 0x" + unknown.ToString("X2", CultureInfo.InvariantCulture));
        }

        return names.Count == 0 ? "（无已知标志）" : string.Join(" | ", names);
    }

    private static void AppendHttp2FrameBody(StringBuilder builder, byte type, byte flags, ReadOnlySpan<byte> body)
    {
        switch (type)
        {
            case 4 when (flags & 0x1) == 0:
                if (body.Length % 6 == 0)
                {
                    builder.AppendLine("设置项：");
                    for (var i = 0; i < body.Length; i += 6)
                    {
                        var id = BinaryPrimitives.ReadUInt16BigEndian(body[i..]);
                        var value = BinaryPrimitives.ReadUInt32BigEndian(body[(i + 2)..]);
                        var name = Http2SettingNames.TryGetValue(id, out var known) ? known : $"未知设置（0x{id.ToString("X4", CultureInfo.InvariantCulture)}）";
                        builder.Append("  ").Append(name).Append(" = ").AppendLine(value.ToString(CultureInfo.InvariantCulture));
                    }
                }
                else
                {
                    builder.Append("载荷：").AppendLine(PreviewHex(body));
                }

                break;
            case 6 when body.Length == 8:
                builder.Append("PING 数据：").AppendLine(ToHex(body));
                break;
            case 7 when body.Length >= 8:
                var lastStream = BinaryPrimitives.ReadUInt32BigEndian(body) & 0x7FFFFFFFu;
                var goAwayError = BinaryPrimitives.ReadUInt32BigEndian(body[4..]);
                builder.Append("最后处理的流 ID：").AppendLine(lastStream.ToString(CultureInfo.InvariantCulture));
                builder.Append("错误码：").AppendLine(DescribeHttp2Error(goAwayError));
                break;
            case 3 when body.Length >= 4:
                builder.Append("错误码：").AppendLine(DescribeHttp2Error(BinaryPrimitives.ReadUInt32BigEndian(body)));
                break;
            case 8 when body.Length >= 4:
                builder.Append("窗口增量：").Append(BinaryPrimitives.ReadUInt32BigEndian(body) & 0x7FFFFFFFu).AppendLine(" B");
                break;
            case 2 when body.Length >= 5:
                builder.Append("依赖流 ID：").Append(BinaryPrimitives.ReadUInt32BigEndian(body) & 0x7FFFFFFFu).AppendLine();
                builder.Append("权重：").AppendLine((body[4] + 1).ToString(CultureInfo.InvariantCulture));
                break;
            default:
                builder.Append("载荷：").Append(PreviewHex(body)).Append('（').Append(body.Length.ToString(CultureInfo.InvariantCulture)).AppendLine(" B）");
                break;
        }
    }

    private static string DescribeHttp2Error(uint code) =>
        Http2ErrorCodes.TryGetValue((int)code, out var name)
            ? $"{name}（{code.ToString(CultureInfo.InvariantCulture)}）"
            : $"未知错误码（{code.ToString(CultureInfo.InvariantCulture)}）";

    private static string PreviewHex(ReadOnlySpan<byte> bytes)
    {
        const int Limit = 32;
        return bytes.Length <= Limit ? ToHex(bytes) : ToHex(bytes[..Limit]) + " …";
    }

    private static string WsOpcodeName(int opcode) => opcode switch
    {
        0 => "Continuation（续帧）",
        1 => "Text（文本帧）",
        2 => "Binary（二进制帧）",
        8 => "Close（关闭连接）",
        9 => "Ping（心跳）",
        10 => "Pong（心跳应答）",
        >= 3 and <= 7 => "保留（非控制帧）",
        _ => "保留（控制帧）",
    };

    private static string ReadableText(ReadOnlySpan<byte> bytes)
    {
        var strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
        try
        {
            var decoded = strict.GetString(bytes);
            if (decoded.All(c => c is '\r' or '\n' or '\t' || c >= ' '))
            {
                return decoded;
            }
        }
        catch (DecoderFallbackException)
        {
            // 不是合法 UTF-8，退回逐字节可打印显示。
        }

        var builder = new StringBuilder(bytes.Length);
        foreach (var b in bytes)
        {
            builder.Append(b is >= 0x20 and <= 0x7e ? (char)b : '·');
        }

        return builder.ToString();
    }

    private static bool IsValidJsonRpcId(JsonElement id) =>
        id.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.Null;

    private static string DescribeJsonRpcId(JsonElement id) => id.ValueKind switch
    {
        JsonValueKind.String => $"\"{id.GetString()}\"（字符串）",
        JsonValueKind.Number => id.GetRawText() + "（数字）",
        JsonValueKind.Null => "null（空）",
        _ => id.GetRawText(),
    };

    private static string DescribeJsonKind(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "对象",
        JsonValueKind.Array => $"数组（{value.GetArrayLength().ToString(CultureInfo.InvariantCulture)} 项）",
        JsonValueKind.String => "字符串",
        JsonValueKind.Number => "数字",
        JsonValueKind.True or JsonValueKind.False => "布尔值",
        JsonValueKind.Null => "null",
        _ => "未知",
    };
}

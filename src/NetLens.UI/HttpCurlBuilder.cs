namespace NetLens.UI;

using System.Text;

/// <summary>
/// 由包原始字节构造 curl 命令（右键「复制为 curl」）：从帧字节里定位 HTTP/1.x 请求行（跳过链路 / IP / TCP 头），
/// 按原型规则生成单行 curl：<c>-X 方法 'http://Host/路径'</c> + 各请求头 <c>-H</c>（Host / Content-Length 交给 curl 自动生成）
/// + 非空正文 <c>--data-raw</c>。找不到请求行或方法 / 目标不合法返回 <c>null</c>（不伪造命令）。
/// </summary>
internal static class HttpCurlBuilder
{
    private static readonly string[] Methods = ["GET", "POST", "PUT", "DELETE", "HEAD", "OPTIONS", "PATCH", "TRACE"];

    private static readonly string[] OmittedHeaders = ["Host", "Content-Length"];

    /// <summary>尝试把原始帧字节解析成 curl 命令；非 HTTP 请求返回 <c>null</c>。</summary>
    /// <param name="raw">原始帧字节（可含以太网 / IP / TCP 头）。</param>
    public static string? TryBuild(ReadOnlySpan<byte> raw)
    {
        if (raw.Length == 0)
        {
            return null;
        }

        var text = Encoding.Latin1.GetString(raw);
        var start = FindRequestStart(text);
        return start < 0 ? null : Build(text[start..]);
    }

    /// <summary>
    /// 在字节文本中定位第一条 HTTP/1.x 请求行起点（方法 + 空格 + 目标 + 版本）：
    /// 按行扫描，并在行内查找合法的请求行（帧头二进制与请求行粘在同一「行」时也能定位）。
    /// </summary>
    private static int FindRequestStart(string text)
    {
        var position = 0;
        while (position < text.Length)
        {
            var lineEnd = text.IndexOf('\n', position);
            var line = lineEnd < 0 ? text[position..] : text[position..lineEnd];
            var offset = FindRequestInLine(line);
            if (offset >= 0)
            {
                return position + offset;
            }

            if (lineEnd < 0)
            {
                break;
            }

            position = lineEnd + 1;
        }

        return -1;
    }

    private static int FindRequestInLine(string line)
    {
        foreach (var method in Methods)
        {
            var search = 0;
            while (search < line.Length)
            {
                var at = line.IndexOf(method, search, StringComparison.Ordinal);
                if (at < 0)
                {
                    break;
                }

                search = at + method.Length;
                if (at > 0 && char.IsAsciiLetterOrDigit(line[at - 1]))
                {
                    continue;
                }

                var afterMethod = at + method.Length;
                if (afterMethod >= line.Length || line[afterMethod] != ' ')
                {
                    continue;
                }

                var rest = line[(afterMethod + 1)..].TrimEnd('\r');
                var versionAt = rest.LastIndexOf(" HTTP/1.", StringComparison.Ordinal);
                if (versionAt <= 0)
                {
                    continue;
                }

                var target = rest[..versionAt];
                if (target.StartsWith('/') || target == "*")
                {
                    return at;
                }
            }
        }

        return -1;
    }

    private static string? Build(string request)
    {
        var separator = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
        var separatorLength = 4;
        if (separator < 0)
        {
            separator = request.IndexOf("\n\n", StringComparison.Ordinal);
            separatorLength = 2;
        }

        var head = separator < 0 ? request : request[..separator];
        var body = separator < 0 ? string.Empty : request[(separator + separatorLength)..];
        var lines = head.Split('\n');
        if (lines.Length == 0)
        {
            return null;
        }

        var requestLine = lines[0].TrimEnd('\r');
        var firstSpace = requestLine.IndexOf(' ');
        var versionAt = requestLine.LastIndexOf(" HTTP/1.", StringComparison.Ordinal);
        if (firstSpace <= 0 || versionAt <= firstSpace)
        {
            return null;
        }

        var method = requestLine[..firstSpace];
        var target = requestLine[(firstSpace + 1)..versionAt];
        string? host = null;
        var headers = new List<string>();
        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var colon = line.IndexOf(':');
            if (colon <= 0)
            {
                continue;
            }

            var name = line[..colon].Trim();
            var value = line[(colon + 1)..].Trim();
            if (string.Equals(name, "Host", StringComparison.OrdinalIgnoreCase))
            {
                host = value;
                continue;
            }

            if (OmittedHeaders.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            headers.Add(line.Trim());
        }

        var url = (string.IsNullOrWhiteSpace(host) ? "http://localhost" : $"http://{host}") + target;
        var builder = new StringBuilder("curl -X ").Append(method).Append(" '").Append(Escape(url)).Append('\'');
        foreach (var header in headers)
        {
            builder.Append(" -H '").Append(Escape(header)).Append('\'');
        }

        if (body.Length > 0 && !string.Equals(method, "GET", StringComparison.Ordinal) && !string.Equals(method, "HEAD", StringComparison.Ordinal))
        {
            builder.Append(" --data-raw '").Append(Escape(body)).Append('\'');
        }

        return builder.ToString();
    }

    private static string Escape(string value) => value.Replace("'", "'\\''", StringComparison.Ordinal);
}

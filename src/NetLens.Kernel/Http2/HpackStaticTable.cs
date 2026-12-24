namespace NetLens.Kernel.Http2;

/// <summary>HPACK 静态表（RFC 7541 附录 A）：索引 1..61，索引 0 占位；解码与编码共用。</summary>
internal static class HpackStaticTable
{
    /// <summary>静态表条目数（不含占位索引 0）。</summary>
    public const int Count = 61;

    /// <summary>静态表（索引 0 为占位空项）。</summary>
    public static readonly (string Name, string Value)[] Entries =
    [
        (string.Empty, string.Empty),
        (":authority", string.Empty),
        (":method", "GET"),
        (":method", "POST"),
        (":path", "/"),
        (":path", "/index.html"),
        (":scheme", "http"),
        (":scheme", "https"),
        (":status", "200"),
        (":status", "204"),
        (":status", "206"),
        (":status", "304"),
        (":status", "400"),
        (":status", "404"),
        (":status", "500"),
        ("accept-charset", string.Empty),
        ("accept-encoding", "gzip, deflate"),
        ("accept-language", string.Empty),
        ("accept-ranges", string.Empty),
        ("accept", string.Empty),
        ("access-control-allow-origin", string.Empty),
        ("age", string.Empty),
        ("allow", string.Empty),
        ("authorization", string.Empty),
        ("cache-control", string.Empty),
        ("content-disposition", string.Empty),
        ("content-encoding", string.Empty),
        ("content-language", string.Empty),
        ("content-length", string.Empty),
        ("content-location", string.Empty),
        ("content-range", string.Empty),
        ("content-type", string.Empty),
        ("cookie", string.Empty),
        ("date", string.Empty),
        ("etag", string.Empty),
        ("expect", string.Empty),
        ("expires", string.Empty),
        ("from", string.Empty),
        ("host", string.Empty),
        ("if-match", string.Empty),
        ("if-modified-since", string.Empty),
        ("if-none-match", string.Empty),
        ("if-range", string.Empty),
        ("if-unmodified-since", string.Empty),
        ("last-modified", string.Empty),
        ("link", string.Empty),
        ("location", string.Empty),
        ("max-forwards", string.Empty),
        ("proxy-authenticate", string.Empty),
        ("proxy-authorization", string.Empty),
        ("range", string.Empty),
        ("referer", string.Empty),
        ("refresh", string.Empty),
        ("retry-after", string.Empty),
        ("server", string.Empty),
        ("set-cookie", string.Empty),
        ("strict-transport-security", string.Empty),
        ("transfer-encoding", string.Empty),
        ("user-agent", string.Empty),
        ("vary", string.Empty),
        ("via", string.Empty),
        ("www-authenticate", string.Empty),
    ];

    /// <summary>按名称与值精确查找（名称/值均为小写原文，Ordinal）；未命中返回 0。</summary>
    /// <param name="name">头名称（HTTP/2 小写）。</param>
    /// <param name="value">头值。</param>
    public static int Find(string name, string value)
    {
        for (var i = 1; i <= Count; i++)
        {
            if (string.Equals(Entries[i].Name, name, StringComparison.Ordinal) &&
                string.Equals(Entries[i].Value, value, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>按名称查找首个条目（名称精确匹配）；未命中返回 0。</summary>
    /// <param name="name">头名称（HTTP/2 小写）。</param>
    public static int FindName(string name)
    {
        for (var i = 1; i <= Count; i++)
        {
            if (string.Equals(Entries[i].Name, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return 0;
    }
}

namespace NetLens.Kernel.Models;

using System.IO.Compression;
using System.Text;

/// <summary>HTTP 消息体：原始字节 + 惰性解压与文本解码缓存。</summary>
public sealed class BodyPayload
{
    private bool _decoded;
    private ReadOnlyMemory<byte> _decodedBytes;

    /// <summary>构造消息体。</summary>
    public BodyPayload(
        ReadOnlyMemory<byte> raw,
        string? contentType = null,
        string? charset = null,
        string? contentEncoding = null,
        BodySource source = BodySource.Captured,
        bool isTruncated = false)
    {
        Raw = raw;
        ContentType = contentType;
        Charset = charset;
        ContentEncoding = contentEncoding;
        Source = source;
        IsTruncated = isTruncated;
    }

    /// <summary>空消息体。</summary>
    public static BodyPayload Empty { get; } = new(ReadOnlyMemory<byte>.Empty);

    /// <summary>原始字节（按传输编码去除 chunk 分帧后、尚未解压）。</summary>
    public ReadOnlyMemory<byte> Raw { get; }

    /// <summary>原始字节长度。</summary>
    public int RawLength => Raw.Length;

    /// <summary>媒体类型（Content-Type 的分号前部分）。</summary>
    public string? ContentType { get; }

    /// <summary>字符集（Content-Type 的 charset 参数）。</summary>
    public string? Charset { get; }

    /// <summary>内容编码（如 gzip/deflate/br）。</summary>
    public string? ContentEncoding { get; }

    /// <summary>消息体来源。</summary>
    public BodySource Source { get; }

    /// <summary>是否因上限或截断而不完整。</summary>
    public bool IsTruncated { get; }

    /// <summary>按 <see cref="ContentEncoding"/> 解压后的字节（gzip/deflate/br；失败回退原始字节，惰性缓存）。</summary>
    public ReadOnlyMemory<byte> Decode()
    {
        if (_decoded)
        {
            return _decodedBytes;
        }

        _decoded = true;
        var encoding = ContentEncoding?.Trim().ToLowerInvariant();
        if (Raw.IsEmpty || string.IsNullOrEmpty(encoding) || encoding == "identity")
        {
            _decodedBytes = Raw;
            return _decodedBytes;
        }

        try
        {
            _decodedBytes = Decompress(Raw, encoding);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException)
        {
            _decodedBytes = Raw;
        }

        return _decodedBytes;
    }

    /// <summary>按字符集（或指定编码）解码为文本；超出 <paramref name="maxChars"/> 截断。</summary>
    public string AsText(Encoding? encoding = null, int maxChars = 1_000_000)
    {
        if (Raw.IsEmpty)
        {
            return string.Empty;
        }

        var bytes = Decode();
        var text = (encoding ?? ResolveEncoding(Charset)).GetString(bytes.Span);
        return maxChars >= 0 && text.Length > maxChars ? text[..maxChars] : text;
    }

    private static ReadOnlyMemory<byte> Decompress(ReadOnlyMemory<byte> raw, string encoding)
    {
        using var input = new MemoryStream(raw.ToArray(), writable: false);
        using Stream decoder = encoding switch
        {
            "gzip" or "x-gzip" => new GZipStream(input, CompressionMode.Decompress),
            "deflate" => new DeflateStream(input, CompressionMode.Decompress),
            "br" => new BrotliStream(input, CompressionMode.Decompress),
            _ => throw new NotSupportedException($"不支持的 Content-Encoding：{encoding}。"),
        };
        using var output = new MemoryStream();
        decoder.CopyTo(output);
        return output.ToArray();
    }

    private static Encoding ResolveEncoding(string? charset)
    {
        if (string.IsNullOrWhiteSpace(charset))
        {
            return Encoding.UTF8;
        }

        return charset.Trim().ToLowerInvariant() switch
        {
            "utf-8" or "utf8" => Encoding.UTF8,
            "us-ascii" or "ascii" => Encoding.ASCII,
            "iso-8859-1" or "latin1" or "latin-1" => Encoding.Latin1,
            "utf-16" or "utf-16le" => Encoding.Unicode,
            "utf-16be" => Encoding.BigEndianUnicode,
            "utf-32" => Encoding.UTF32,
            _ => Encoding.UTF8,
        };
    }
}

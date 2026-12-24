namespace NetLens.Modules.WeChat;

using System.Buffers.Binary;
using System.Text;
using NetLens.Kernel.WeChat;

/// <summary>解析后的明文包：头部、条目索引与数据区。</summary>
/// <param name="Header">头部。</param>
/// <param name="Entries">条目（偏移相对数据区起点）。</param>
/// <param name="Data">数据区字节（只读窗口）。</param>
public sealed record WxapkgArchive(WxapkgHeader Header, IReadOnlyList<WxapkgEntry> Entries, ReadOnlyMemory<byte> Data);

/// <summary>
/// 明文 <c>wxapkg</c> 解析：14 字节文件头（<c>0xBE</c>…<c>0xED</c>）+ 索引区（文件数 + 条目）+ 数据区。
/// 校验边界、条目数/单文件/总量上限与重复条目；不修改、不重打包。
/// </summary>
public static class WxapkgReader
{
    private const int FileHeaderBytes = 14;
    private const byte StartMarker = 0xBE;
    private const byte EndMarker = 0xED;
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>解析明文包。</summary>
    /// <param name="plain">明文包字节。</param>
    /// <param name="options">解包选项（解析阶段先用条目/大小上限）。</param>
    public static WxapkgArchive Read(ReadOnlyMemory<byte> plain, UnpackOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var span = plain.Span;
        if (span.Length < FileHeaderBytes + 4)
        {
            throw new WxapkgException("WX-3003", "wxapkg 长度不足，无法解析头部。");
        }

        if (span[0] != StartMarker || span[13] != EndMarker)
        {
            throw new WxapkgException("WX-3003", "wxapkg 魔数不符（应为 0xBE … 0xED）。");
        }

        var version = BinaryPrimitives.ReadInt32BigEndian(span[1..5]);
        var indexSize = BinaryPrimitives.ReadInt32BigEndian(span[5..9]);
        var dataSize = BinaryPrimitives.ReadInt32BigEndian(span[9..13]);
        if (indexSize < 4 || dataSize < 0 || FileHeaderBytes + (long)indexSize + dataSize > span.Length)
        {
            throw new WxapkgException("WX-3003", "wxapkg 索引区/数据区边界不合法。");
        }

        var indexStart = FileHeaderBytes;
        var dataStart = indexStart + indexSize;
        var fileCount = BinaryPrimitives.ReadInt32BigEndian(span[indexStart..]);
        if (fileCount <= 0 || fileCount > options.MaxEntries)
        {
            throw new WxapkgException("WX-3003", $"wxapkg 文件数不合法：{fileCount}（上限 {options.MaxEntries}）。");
        }

        var entries = new List<WxapkgEntry>(Math.Min(fileCount, 256));
        var names = new HashSet<string>(StringComparer.Ordinal);
        var totalBytes = 0L;
        var pos = indexStart + 4;
        for (var i = 0; i < fileCount; i++)
        {
            if (pos + 4 > indexStart + indexSize)
            {
                throw new WxapkgException("WX-3003", "wxapkg 索引区被截断。");
            }

            var nameLength = BinaryPrimitives.ReadInt32BigEndian(span[pos..]);
            pos += 4;
            if (nameLength <= 0 || pos + nameLength + 8 > indexStart + indexSize)
            {
                throw new WxapkgException("WX-3003", "wxapkg 条目名长度不合法。");
            }

            string name;
            try
            {
                name = StrictUtf8.GetString(span.Slice(pos, nameLength));
            }
            catch (DecoderFallbackException)
            {
                throw new WxapkgException("WX-3004", "wxapkg 条目名不是合法 UTF-8。");
            }

            pos += nameLength;
            var offset = BinaryPrimitives.ReadInt32BigEndian(span[pos..]);
            var size = BinaryPrimitives.ReadInt32BigEndian(span[(pos + 4)..]);
            pos += 8;

            var normalized = PackagePathGuard.Normalize(name);
            if (!names.Add(normalized))
            {
                throw new WxapkgException("WX-3003", $"wxapkg 条目重复：{normalized}");
            }

            if (offset < 0 || size < 0 || (long)offset + size > dataSize)
            {
                throw new WxapkgException("WX-3003", $"wxapkg 条目越界：{normalized}");
            }

            if (size > options.MaxFileBytes)
            {
                throw new WxapkgException("WX-3005", $"条目超过单文件上限：{normalized}（{size} 字节）。");
            }

            totalBytes += size;
            if (totalBytes > options.MaxTotalBytes)
            {
                throw new WxapkgException("WX-3005", "解包总量超过上限。");
            }

            entries.Add(new WxapkgEntry(name, offset, size, ClassifyKind(normalized)));
        }

        var header = new WxapkgHeader(version, indexSize, dataSize, fileCount, FileHeaderBytes + (long)indexSize + dataSize);
        return new WxapkgArchive(header, entries, plain.Slice(dataStart, dataSize));
    }

    /// <summary>按扩展名判定文件类型（仅用于展示/解码选择）。</summary>
    /// <param name="path">条目相对路径。</param>
    public static MiniProgramFileKind ClassifyKind(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".js" => MiniProgramFileKind.JavaScript,
            ".json" => MiniProgramFileKind.Json,
            ".wxml" => MiniProgramFileKind.Wxml,
            ".wxss" => MiniProgramFileKind.Wxss,
            ".wxs" => MiniProgramFileKind.Wxs,
            ".map" => MiniProgramFileKind.SourceMap,
            ".wasm" => MiniProgramFileKind.Wasm,
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".ico" => MiniProgramFileKind.Image,
            ".mp3" or ".mp4" or ".wav" or ".m4a" or ".aac" or ".ogg" => MiniProgramFileKind.Media,
            ".ttf" or ".otf" or ".woff" or ".woff2" => MiniProgramFileKind.Font,
            _ => MiniProgramFileKind.Other,
        };
    }
}

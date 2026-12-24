namespace NetLens.Kernel.Http2;

using System.Text;

/// <summary>
/// HPACK 解码器（RFC 7541）：索引头字段、增量索引/无索引/永不索引字面量、动态表尺寸更新与 Huffman 字符串。
/// 每个方向一个实例（动态表按方向独立）。
/// </summary>
public sealed class HpackDecoder
{
    private const int DefaultTableSize = 4096;

    private readonly List<(string Name, string Value)> _dynamic = [];
    private int _maxSize = DefaultTableSize;
    private int _size;

    /// <summary>解码一个完整头部块（HEADERS/CONTINUATION 的 END_HEADERS 之后的字节）。</summary>
    /// <param name="block">头部块字节。</param>
    public IReadOnlyList<(string Name, string Value)> Decode(ReadOnlySpan<byte> block)
    {
        var headers = new List<(string Name, string Value)>(12);
        var pos = 0;
        while (pos < block.Length)
        {
            var first = block[pos];
            if ((first & 0x80) != 0)
            {
                var index = ReadInt(block, ref pos, 7);
                headers.Add(Get(index));
                continue;
            }

            if ((first & 0x40) != 0)
            {
                var index = ReadInt(block, ref pos, 6);
                var name = index == 0 ? ReadString(block, ref pos) : Get(index).Name;
                var value = ReadString(block, ref pos);
                headers.Add((name, value));
                AddDynamic(name, value);
                continue;
            }

            if ((first & 0x20) != 0)
            {
                Resize(ReadInt(block, ref pos, 5));
                continue;
            }

            var nameIndex = ReadInt(block, ref pos, 4);
            var literalName = nameIndex == 0 ? ReadString(block, ref pos) : Get(nameIndex).Name;
            headers.Add((literalName, ReadString(block, ref pos)));
        }

        return headers;
    }

    private (string Name, string Value) Get(int index)
    {
        if (index <= 0)
        {
            throw new FormatException("HPACK 索引为 0。");
        }

        if (index <= HpackStaticTable.Count)
        {
            return HpackStaticTable.Entries[index];
        }

        var dynamicIndex = index - HpackStaticTable.Count - 1;
        if (dynamicIndex >= _dynamic.Count)
        {
            throw new FormatException($"HPACK 动态表索引越界：{index}。");
        }

        return _dynamic[dynamicIndex];
    }

    private void AddDynamic(string name, string value)
    {
        var entrySize = Encoding.UTF8.GetByteCount(name) + Encoding.UTF8.GetByteCount(value) + 32;
        if (entrySize > _maxSize)
        {
            _dynamic.Clear();
            _size = 0;
            return;
        }

        _dynamic.Insert(0, (name, value));
        _size += entrySize;
        while (_size > _maxSize && _dynamic.Count > 0)
        {
            _size -= EntrySize(_dynamic[^1]);
            _dynamic.RemoveAt(_dynamic.Count - 1);
        }
    }

    private void Resize(int maxSize)
    {
        _maxSize = Math.Max(0, maxSize);
        while (_size > _maxSize && _dynamic.Count > 0)
        {
            _size -= EntrySize(_dynamic[^1]);
            _dynamic.RemoveAt(_dynamic.Count - 1);
        }
    }

    private static int EntrySize((string Name, string Value) entry) =>
        Encoding.UTF8.GetByteCount(entry.Name) + Encoding.UTF8.GetByteCount(entry.Value) + 32;

    private static int ReadInt(ReadOnlySpan<byte> data, ref int pos, int prefixBits)
    {
        if (pos >= data.Length)
        {
            throw new FormatException("HPACK 整数被截断。");
        }

        var mask = (1 << prefixBits) - 1;
        var value = data[pos++] & mask;
        if (value < mask)
        {
            return value;
        }

        var shift = 0;
        while (pos < data.Length)
        {
            var next = data[pos++];
            value += (next & 0x7f) << shift;
            if ((next & 0x80) == 0)
            {
                return value;
            }

            shift += 7;
            if (shift > 28)
            {
                break;
            }
        }

        throw new FormatException("HPACK 整数过长。");
    }

    private static string ReadString(ReadOnlySpan<byte> data, ref int pos)
    {
        if (pos >= data.Length)
        {
            throw new FormatException("HPACK 字符串被截断。");
        }

        var huffman = (data[pos] & 0x80) != 0;
        var length = ReadInt(data, ref pos, 7);
        if (pos + length > data.Length)
        {
            throw new FormatException("HPACK 字符串长度越界。");
        }

        var bytes = data.Slice(pos, length);
        pos += length;
        return huffman ? HpackHuffman.DecodeString(bytes) : Encoding.UTF8.GetString(bytes);
    }
}

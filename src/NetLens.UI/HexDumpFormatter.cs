namespace NetLens.UI;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 字节查看器文本（纯函数，§24.2 B9–B12）：固定宽度数据行 + 两行表头（列名 / 字节序号标尺），
/// 每行字节数可切 8 / 16 / 32；行宽固定，所以「文本选区字符索引 ↔ 字节偏移」是纯算术，
/// 选区信息条与查找定位直接复用（<see cref="TryMapSelection"/> / <see cref="TrySelectRange"/>）。
/// </summary>
internal static class HexDumpFormatter
{
    /// <summary>字节查看器单次展示的最大字节数（避免大包拖慢界面）。</summary>
    public const int MaxBytes = 4096;

    /// <summary>默认每行字节数。</summary>
    public const int DefaultBytesPerRow = 16;

    /// <summary>查找命中上限（超出置 <see cref="HexFindResult.Truncated"/>）。</summary>
    public const int MaxHits = 500;

    private const int GroupSize = 8;
    private const int OffsetWidth = 8;

    /// <summary>行号列宽（4096 B 最多 256 行，4 位足够）。</summary>
    private const int LineNoWidth = 4;

    /// <summary>把以空白分隔的十六进制字节串（如 <c>45 00 3C</c>）构建为转储；非法片段处停止。</summary>
    /// <param name="hex">十六进制字节串（也支持无分隔的偶数长度串）。</param>
    /// <param name="bytesPerRow">每行字节数（8 / 16 / 32，非法值回落到 16）。</param>
    /// <param name="encoding">文本列编码（Auto 先严格 UTF-8，失败回退 Latin-1）。</param>
    /// <param name="upperCase">Hex 是否大写（缺省小写）。</param>
    /// <param name="offsetBase">偏移列基数（16 / 10，非法值回落到 16）。</param>
    /// <param name="spaced">是否按「每字节 2 位 + 1 空格、8 字节分组」格式化；<c>false</c> 为紧凑排列。</param>
    public static HexDump Build(
        string? hex,
        int bytesPerRow = DefaultBytesPerRow,
        ByteTextEncoding encoding = ByteTextEncoding.Auto,
        bool upperCase = false,
        int offsetBase = 16,
        bool spaced = true) => Build(Parse(hex), bytesPerRow, encoding, upperCase, offsetBase, spaced);

    /// <summary>把字节序列构建为转储（空序列返回空文本）。</summary>
    /// <param name="bytes">原始字节。</param>
    /// <param name="bytesPerRow">每行字节数（8 / 16 / 32，非法值回落到 16）。</param>
    /// <param name="encoding">文本列编码（Auto 先严格 UTF-8，失败回退 Latin-1）。</param>
    /// <param name="upperCase">Hex 是否大写（缺省小写）。</param>
    /// <param name="offsetBase">偏移列基数（16 / 10，非法值回落到 16）。</param>
    /// <param name="spaced">是否按「每字节 2 位 + 1 空格、8 字节分组」格式化；<c>false</c> 为紧凑排列。</param>
    public static HexDump Build(
        ReadOnlySpan<byte> bytes,
        int bytesPerRow = DefaultBytesPerRow,
        ByteTextEncoding encoding = ByteTextEncoding.Auto,
        bool upperCase = false,
        int offsetBase = 16,
        bool spaced = true)
    {
        var data = bytes.ToArray();
        var perRow = Normalize(bytesPerRow);
        var radix = offsetBase == 10 ? 10 : 16;
        var prefix = PrefixWidth;
        var hexWidth = HexWidth(perRow, spaced);
        var textStart = prefix + hexWidth + 2;
        var rowLength = textStart + perRow + 1;
        if (data.Length == 0)
        {
            return new HexDump(string.Empty, data, 0, perRow, prefix, textStart, rowLength, spaced);
        }

        // 编码回退按整窗判一次（与 §24.2 B6 一致），避免逐行给出不同编码
        var effective = ResolveEncoding(data, encoding, out var fallback);
        var header = HeaderLine(hexWidth, perRow, encoding, fallback, upperCase, spaced);
        var ruler = RulerLine(perRow, prefix, rowLength, spaced);
        var rows = (data.Length + perRow - 1) / perRow;
        var builder = new StringBuilder(((rowLength + 1) * (rows + 2)) + 16);
        builder.Append(header).Append('\n').Append(ruler).Append('\n');
        for (var row = 0; row < rows; row++)
        {
            if (row > 0)
            {
                builder.Append('\n');
            }

            var start = row * perRow;
            var slice = data.AsSpan(start, Math.Min(perRow, data.Length - start));
            builder.Append((row + 1).ToString(CultureInfo.InvariantCulture).PadLeft(LineNoWidth)).Append(' ');
            builder.Append(HexFormat.FormatOffset(start, radix)).Append("  ");
            builder.Append(FormatHexRow(slice, upperCase, spaced).PadRight(hexWidth));
            builder.Append(" |");
            builder.Append(HexFormat.ToText(slice, effective, out _, out _).PadRight(perRow));
            builder.Append('|');
        }

        var bodyStart = header.Length + 1 + ruler.Length + 1;
        return new HexDump(builder.ToString(), data, bodyStart, perRow, prefix, textStart, rowLength, spaced);
    }

    /// <summary>单行 Hex 列文本：宽松模式每字节 2 位 + 1 空格（8 字节加 1 空格分组），紧凑模式字节相邻仅在 8 字节分组处留 1 空格。</summary>
    private static string FormatHexRow(ReadOnlySpan<byte> slice, bool upperCase, bool spaced)
    {
        if (spaced)
        {
            return HexFormat.ToHex(slice, upperCase);
        }

        var format = upperCase ? "X2" : "x2";
        var builder = new StringBuilder((slice.Length * 2) + 4);
        for (var i = 0; i < slice.Length; i++)
        {
            builder.Append(slice[i].ToString(format));
            if ((i + 1) % GroupSize == 0 && i < slice.Length - 1)
            {
                builder.Append(' ');
            }
        }

        return builder.ToString();
    }

    /// <summary>把转储文本格式化为字符串（含表头两行）。</summary>
    /// <param name="hex">十六进制字节串。</param>
    /// <param name="bytesPerRow">每行字节数。</param>
    /// <param name="encoding">文本列编码。</param>
    /// <param name="upperCase">Hex 是否大写。</param>
    /// <param name="offsetBase">偏移列基数。</param>
    /// <param name="spaced">是否宽松排列（每字节 2 位 + 空格）；<c>false</c> 为紧凑排列。</param>
    public static string Format(
        string? hex,
        int bytesPerRow = DefaultBytesPerRow,
        ByteTextEncoding encoding = ByteTextEncoding.Auto,
        bool upperCase = false,
        int offsetBase = 16,
        bool spaced = true) => Build(hex, bytesPerRow, encoding, upperCase, offsetBase, spaced).Text;

    /// <summary>把字节序列格式化为转储文本（含表头两行）。</summary>
    /// <param name="bytes">原始字节。</param>
    /// <param name="bytesPerRow">每行字节数。</param>
    /// <param name="encoding">文本列编码。</param>
    /// <param name="upperCase">Hex 是否大写。</param>
    /// <param name="offsetBase">偏移列基数。</param>
    /// <param name="spaced">是否宽松排列（每字节 2 位 + 空格）；<c>false</c> 为紧凑排列。</param>
    public static string Format(
        ReadOnlySpan<byte> bytes,
        int bytesPerRow = DefaultBytesPerRow,
        ByteTextEncoding encoding = ByteTextEncoding.Auto,
        bool upperCase = false,
        int offsetBase = 16,
        bool spaced = true) => Build(bytes, bytesPerRow, encoding, upperCase, offsetBase, spaced).Text;

    /// <summary>把文本选区（字符索引，末端不含）映射为字节偏移与长度；没有可用字节返回 <c>false</c>。</summary>
    /// <param name="dump">转储。</param>
    /// <param name="startChar">选区起点字符索引。</param>
    /// <param name="endChar">选区终点字符索引（不含）。</param>
    /// <param name="offset">字节偏移。</param>
    /// <param name="length">字节长度（至少 1）。</param>
    public static bool TryMapSelection(HexDump dump, int startChar, int endChar, out int offset, out int length)
    {
        ArgumentNullException.ThrowIfNull(dump);
        offset = 0;
        length = 0;
        if (dump.Bytes.Length == 0)
        {
            return false;
        }

        var lastChar = Math.Max(startChar, endChar) - 1;
        if (lastChar < Math.Min(startChar, endChar))
        {
            return false;
        }

        offset = ByteAt(dump, Math.Min(startChar, endChar));
        var last = Math.Max(offset, ByteAt(dump, lastChar));
        length = last - offset + 1;
        return true;
    }

    /// <summary>求字节区间在转储文本中的字符区间（Hex 列），用于把查找命中变成选区。</summary>
    /// <param name="dump">转储。</param>
    /// <param name="offset">字节偏移。</param>
    /// <param name="length">字节长度。</param>
    /// <param name="startChar">选区起点字符索引。</param>
    /// <param name="endChar">选区终点字符索引（不含）。</param>
    public static bool TrySelectRange(HexDump dump, int offset, int length, out int startChar, out int endChar)
    {
        ArgumentNullException.ThrowIfNull(dump);
        startChar = 0;
        endChar = 0;
        if (dump.Bytes.Length == 0 || length <= 0 || offset < 0 || offset >= dump.Bytes.Length)
        {
            return false;
        }

        var last = Math.Min(offset + length - 1, dump.Bytes.Length - 1);
        startChar = BodyChar(dump, offset);
        endChar = BodyChar(dump, last) + 2;
        return true;
    }

    /// <summary>
    /// 在当前转储里查找（§24.2（10）自动模式）：去掉 <c>0x</c> / 空白 / 逗号后全为十六进制且偶数位，
    /// 并且原文含分隔或 <c>0x</c> 或长度 ≥ 4 时按 Hex，否则按查询的 UTF-8 字节；命中不重叠、上限 500。
    /// </summary>
    /// <param name="dump">转储。</param>
    /// <param name="query">查询文本。</param>
    public static HexFindResult Find(HexDump? dump, string? query) => Find(dump, query, HexFindMode.Auto, out _);

    /// <summary>
    /// 按指定模式在当前转储里查找：自动（缺省，Hex/文本自适应）/ Hex（可带 0x、空格、逗号，必须为偶数位十六进制）/ 文本（UTF-8）。
    /// 命中不重叠、上限 <see cref="MaxHits"/>；Hex 模式给出非法输入原因。
    /// </summary>
    /// <param name="dump">转储。</param>
    /// <param name="query">查询文本。</param>
    /// <param name="mode">查找模式。</param>
    /// <param name="error">输入非法时的原因（合法或空查询为 <c>null</c>）。</param>
    public static HexFindResult Find(HexDump? dump, string? query, HexFindMode mode, out string? error)
    {
        error = null;
        var trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return new HexFindResult([], 0, false);
        }

        byte[] needle;
        if (mode == HexFindMode.Text)
        {
            needle = Encoding.UTF8.GetBytes(trimmed);
        }
        else if (mode == HexFindMode.Hex)
        {
            var compact = trimmed.Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace(",", string.Empty, StringComparison.Ordinal)
                .Replace(" ", string.Empty, StringComparison.Ordinal)
                .Replace("\t", string.Empty, StringComparison.Ordinal);
            if (compact.Length == 0 || compact.Length % 2 != 0 || !compact.All(Uri.IsHexDigit))
            {
                error = "Hex 查询需为偶数位十六进制（如 45 00 7f）";
                return new HexFindResult([], 0, false);
            }

            needle = new byte[compact.Length / 2];
            for (var i = 0; i < needle.Length; i++)
            {
                needle[i] = byte.Parse(compact.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
        }
        else
        {
            needle = ParseQuery(trimmed);
        }

        if (dump is null || needle.Length == 0 || dump.Bytes.Length < needle.Length)
        {
            return new HexFindResult([], needle.Length, false);
        }

        var hits = new List<int>();
        var span = dump.Bytes.AsSpan();
        var start = 0;
        while (start <= span.Length - needle.Length)
        {
            var found = span[start..].IndexOf(needle);
            if (found < 0)
            {
                break;
            }

            if (hits.Count == MaxHits)
            {
                return new HexFindResult(hits, needle.Length, true);
            }

            var offset = start + found;
            hits.Add(offset);
            start = offset + needle.Length;
        }

        return new HexFindResult(hits, needle.Length, false);
    }

    /// <summary>
    /// 协议分区色带（§24.2（4））：按字节区间把 Hex 列（或文本列）切成连续片段，片段按行断开、含同一分区内字节间的分隔空格。
    /// 返回的字符区间与 <see cref="HexDump.Text"/> 的索引一致，供上色时直接切片；未覆盖的字节不着色。
    /// </summary>
    /// <param name="dump">转储。</param>
    /// <param name="regions">协议分区（偏移相对本转储的 0 号字节）。</param>
    /// <param name="textColumn">为 <c>true</c> 时返回文本列区间（每字节 1 字符），否则 Hex 列（每字节 2 字符）。</param>
    public static IReadOnlyList<HexSegment> Band(HexDump? dump, IReadOnlyList<ByteRegion>? regions, bool textColumn = false)
    {
        var segments = new List<HexSegment>();
        if (dump is null || regions is not { Count: > 0 } || dump.Bytes.Length == 0)
        {
            return segments;
        }

        var kinds = new ByteRegionKind?[dump.Bytes.Length];
        foreach (var region in regions)
        {
            for (var i = Math.Max(0, region.Offset); i < Math.Min(dump.Bytes.Length, region.Offset + region.Length); i++)
            {
                kinds[i] = region.Kind;
            }
        }

        foreach (var (start, length, kind) in Collect(dump, kinds, textColumn))
        {
            segments.Add(new HexSegment(start, length, kind));
        }

        return segments;
    }

    /// <summary>
    /// 选区备注标记（§24.2（11））：备注覆盖的字节在 Hex 列（或文本列）切成连续片段，供行内加下划线。
    /// 字符映射与 <see cref="Band"/> 同一套规则（不跨行合并、同一备注内字节间的空格并入）。
    /// </summary>
    /// <param name="dump">转储。</param>
    /// <param name="ranges">备注覆盖的字节区间（偏移相对本转储的 0 号字节）。</param>
    /// <param name="textColumn">为 <c>true</c> 时返回文本列区间，否则 Hex 列。</param>
    public static IReadOnlyList<HexMark> Marks(HexDump? dump, IEnumerable<ByteRange>? ranges, bool textColumn = false)
    {
        var marks = new List<HexMark>();
        if (dump is null || ranges is null || dump.Bytes.Length == 0)
        {
            return marks;
        }

        var noted = new bool?[dump.Bytes.Length];
        foreach (var range in ranges)
        {
            for (var i = Math.Max(0, range.Offset); i < Math.Min(dump.Bytes.Length, range.Offset + range.Length); i++)
            {
                noted[i] = true;
            }
        }

        foreach (var (start, length, _) in Collect(dump, noted, textColumn))
        {
            marks.Add(new HexMark(start, length));
        }

        return marks;
    }

    /// <summary>
    /// 字节 → 字符区间：<paramref name="values"/> 下标即字节偏移，非空处连续成段（行尾断开，空格并入同段）。
    /// 色带与备注标记共用这一份映射，保证两列区间严格对齐。
    /// </summary>
    private static List<(int Start, int Length, T Value)> Collect<T>(HexDump dump, T?[]? values, bool textColumn)
        where T : struct
    {
        var segments = new List<(int Start, int Length, T Value)>();
        if (values is null)
        {
            return segments;
        }

        var rowStride = dump.RowLength + 1;
        T? current = null;
        var start = 0;
        var end = 0;
        for (var row = 0; row * dump.BytesPerRow < dump.Bytes.Length; row++)
        {
            var rowStart = dump.BodyStart + (row * rowStride);
            for (var column = 0; column < dump.BytesPerRow; column++)
            {
                var index = (row * dump.BytesPerRow) + column;
                if (index >= dump.Bytes.Length)
                {
                    break;
                }

                var value = values[index];
                if (value is null)
                {
                    if (current is not null)
                    {
                        segments.Add((start, end - start, current.Value));
                        current = null;
                    }

                    continue;
                }

                var charStart = rowStart + (textColumn ? dump.TextStart + column : dump.PrefixWidth + SlotPosition(column, dump.Spaced));
                var charWidth = textColumn ? 1 : 2;
                if (current is { } active && EqualityComparer<T>.Default.Equals(active, value.Value))
                {
                    end = charStart + charWidth;
                    continue;
                }

                if (current is not null)
                {
                    segments.Add((start, end - start, current.Value));
                }

                current = value;
                start = charStart;
                end = charStart + charWidth;
            }

            // 色带不跨行合并，避免行尾空格被染色
            if (current is not null)
            {
                segments.Add((start, end - start, current.Value));
                current = null;
            }
        }

        return segments;
    }

    /// <summary>
    /// 悬停命中（§24.2（4））：转储文本的字符索引 → 字节偏移，Hex 列与文本列都归到同一字节；
    /// 表头 / 标尺 / 行号 / 偏移列 / 行尾竖线与留白一律返回 <c>false</c>。
    /// </summary>
    /// <param name="dump">转储。</param>
    /// <param name="charIndex">字符索引（来自文本布局命中）。</param>
    /// <param name="index">字节偏移。</param>
    public static bool TryByteAt(HexDump dump, int charIndex, out int index)
    {
        ArgumentNullException.ThrowIfNull(dump);
        index = 0;
        if (dump.Bytes.Length == 0 || charIndex < dump.BodyStart)
        {
            return false;
        }

        var relative = charIndex - dump.BodyStart;
        var row = relative / (dump.RowLength + 1);
        var column = relative % (dump.RowLength + 1);
        var first = row * dump.BytesPerRow;
        if (first >= dump.Bytes.Length)
        {
            return false;
        }

        int slot;
        if (column >= dump.TextStart)
        {
            slot = column - dump.TextStart;
            if (slot >= dump.BytesPerRow)
            {
                return false;
            }
        }
        else if (column >= dump.PrefixWidth && column < dump.TextStart - 2)
        {
            slot = SlotIndex(column - dump.PrefixWidth, dump.Spaced, dump.BytesPerRow);
        }
        else
        {
            return false;
        }

        if (first + slot >= dump.Bytes.Length)
        {
            return false;
        }

        index = first + slot;
        return true;
    }

    /// <summary>
    /// 表头第一行：行号 / 偏移 / Hex / 文本（按显示宽度补齐，保证与数据列对齐；文本列头标明有效编码）。
    /// Hex 列头按原型动态拼接：宽松 / 紧凑、8B 分组、大写标记。
    /// </summary>
    private static string HeaderLine(int hexWidth, int bytesPerRow, ByteTextEncoding requested, bool fallback, bool upperCase, bool spaced)
    {
        var textLabel = fallback
            ? HexFormat.ColumnHeaders(ByteTextEncoding.Auto, "Latin-1", true).Text
            : HexFormat.ColumnHeaders(requested).Text;
        var hexLabel = "Hex（每字节 2 位" + (spaced ? " + 空格" : "·紧凑") + (bytesPerRow >= 16 ? " · 8B 分组" : string.Empty) + "）" + (upperCase ? " 大写" : string.Empty);
        return PadDisplay("行号", LineNoWidth) + ' ' + PadDisplay("偏移", OffsetWidth) + "  " +
            PadDisplay(hexLabel, hexWidth) + "  " + textLabel;
    }

    /// <summary>整窗解析实际生效的文本编码（Auto：严格 UTF-8 不通过则回退 Latin-1）。</summary>
    private static ByteTextEncoding ResolveEncoding(ReadOnlySpan<byte> bytes, ByteTextEncoding requested, out bool fallback)
    {
        _ = HexFormat.ToText(bytes, requested, out _, out fallback);
        return requested == ByteTextEncoding.Auto
            ? fallback ? ByteTextEncoding.Latin1 : ByteTextEncoding.Utf8
            : requested;
    }

    /// <summary>表头第二行：Hex 列下方的字节序号标尺（与 Hex 字节逐列对齐；紧凑模式仅保留 8B 分组间隙）。</summary>
    private static string RulerLine(int bytesPerRow, int prefix, int rowLength, bool spaced)
    {
        var builder = new StringBuilder(rowLength).Append(' ', prefix);
        for (var i = 0; i < bytesPerRow; i++)
        {
            if (spaced)
            {
                if (i > 0)
                {
                    builder.Append(' ');
                    if (i % GroupSize == 0)
                    {
                        builder.Append(' ');
                    }
                }
            }
            else if (i > 0 && i % GroupSize == 0)
            {
                builder.Append(' ');
            }

            builder.Append(i.ToString("X2", CultureInfo.InvariantCulture));
        }

        return builder.ToString().PadRight(rowLength);
    }

    private static int ByteAt(HexDump dump, int charIndex)
    {
        var relative = Math.Max(0, charIndex - dump.BodyStart);
        var row = relative / (dump.RowLength + 1);
        var column = relative % (dump.RowLength + 1);
        var index = column >= dump.TextStart
            ? Math.Min(column - dump.TextStart, dump.BytesPerRow - 1)
            : column >= dump.PrefixWidth
                ? Math.Min(SlotIndex(column - dump.PrefixWidth, dump.Spaced, dump.BytesPerRow), dump.BytesPerRow - 1)
                : 0;
        return Math.Clamp((row * dump.BytesPerRow) + Math.Max(0, index), 0, dump.Bytes.Length - 1);
    }

    /// <summary>字节 <paramref name="index"/> 在数据行内的 Hex 列字符位（该字节第 1 位十六进制）。</summary>
    private static int BodyChar(HexDump dump, int index) =>
        dump.BodyStart + ((index / dump.BytesPerRow) * (dump.RowLength + 1)) + dump.PrefixWidth + SlotPosition(index % dump.BytesPerRow, dump.Spaced);

    /// <summary>Hex 列内第 i 个字节槽的字符位（宽松：2 位 + 空格，第 8 字节后多 1 个分组空格；紧凑：字节相邻，分组处 1 空格）。</summary>
    private static int SlotPosition(int index, bool spaced)
    {
        if (spaced)
        {
            return (index * 3) + (index >= GroupSize ? 1 : 0);
        }

        return (index * 2) + (index / GroupSize);
    }

    /// <summary>Hex 列内字符位 → 字节槽序号（分组间隙归到前一字节）。</summary>
    private static int SlotIndex(int column, bool spaced, int bytesPerRow)
    {
        var slot = 0;
        for (var i = 1; i < bytesPerRow; i++)
        {
            if (SlotPosition(i, spaced) > column)
            {
                break;
            }

            slot = i;
        }

        return slot;
    }

    private static int HexWidth(int bytesPerRow, bool spaced) => spaced
        ? (bytesPerRow * 3) - 1 + ((bytesPerRow - 1) / GroupSize)
        : (bytesPerRow * 2) + ((bytesPerRow - 1) / GroupSize);

    private static int PrefixWidth => LineNoWidth + 1 + OffsetWidth + 2;

    private static int Normalize(int bytesPerRow) => bytesPerRow is 8 or 16 or 32 ? bytesPerRow : DefaultBytesPerRow;

    private static byte[] ParseQuery(string? query)
    {
        var trimmed = query?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            return [];
        }

        var compact = trimmed.Replace("0x", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace(",", string.Empty, StringComparison.Ordinal)
            .Replace(" ", string.Empty, StringComparison.Ordinal);
        var isHex = compact.Length > 0 && compact.Length % 2 == 0 && compact.All(Uri.IsHexDigit)
            && (compact.Length >= 4 || compact.Length != trimmed.Length);
        if (!isHex)
        {
            return Encoding.UTF8.GetBytes(trimmed);
        }

        var bytes = new byte[compact.Length / 2];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = byte.Parse(compact.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        }

        return bytes;
    }

    /// <summary>按显示宽度补齐（CJK 字符占 2 个等宽字符位）。</summary>
    private static string PadDisplay(string text, int width)
    {
        var current = text.Sum(c => c > '\u2E7F' ? 2 : 1);
        return current >= width ? text : text + new string(' ', width - current);
    }

    private static byte[] Parse(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return [];
        }

        var list = new List<byte>(hex.Length / 3 + 1);
        var span = hex.AsSpan();
        var index = 0;
        while (index < span.Length)
        {
            while (index < span.Length && char.IsWhiteSpace(span[index]))
            {
                index++;
            }

            if (index >= span.Length)
            {
                break;
            }

            var start = index;
            while (index < span.Length && !char.IsWhiteSpace(span[index]))
            {
                index++;
            }

            var token = span[start..index];
            if (token.Length % 2 != 0)
            {
                break;
            }

            var valid = true;
            for (var i = 0; i < token.Length; i += 2)
            {
                if (!byte.TryParse(token.Slice(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
                {
                    valid = false;
                    break;
                }

                list.Add(value);
            }

            if (!valid)
            {
                break;
            }
        }

        return [.. list];
    }
}

/// <summary>字节查看器查找模式（原型 binv-find 模式按钮：自动 / Hex / 文本）。</summary>
internal enum HexFindMode
{
    /// <summary>自动：含空格 / 0x / 4 位以上偶数位十六进制按 Hex，否则按文本。</summary>
    Auto,

    /// <summary>强制按十六进制字节序列查找。</summary>
    Hex,

    /// <summary>强制按 UTF-8 文本查找。</summary>
    Text,
}

/// <summary>构建好的转储文本与选区 / 命中映射所需的位置信息。</summary>
/// <param name="Text">完整文本（两行表头 + 数据行）。</param>
/// <param name="Bytes">原始字节。</param>
/// <param name="BodyStart">第一条数据行的字符索引。</param>
/// <param name="BytesPerRow">每行字节数。</param>
/// <param name="PrefixWidth">数据行前缀宽度（行号 + 偏移）。</param>
/// <param name="TextStart">文本列在行内的起始字符位。</param>
/// <param name="RowLength">单行字符数（含行尾 <c>|</c>）。</param>
/// <param name="Spaced">Hex 列是否宽松排列（每字节 2 位 + 1 空格、8 字节分组）；<c>false</c> 为紧凑排列。</param>
internal sealed record HexDump(string Text, byte[] Bytes, int BodyStart, int BytesPerRow, int PrefixWidth, int TextStart, int RowLength, bool Spaced = true);

/// <summary>查找结果：命中偏移、查询字节长度与是否因上限截断。</summary>
/// <param name="Offsets">命中字节偏移（升序）。</param>
/// <param name="Length">命中字节长度。</param>
/// <param name="Truncated">是否超过 <see cref="HexDumpFormatter.MaxHits"/>。</param>
internal sealed record HexFindResult(IReadOnlyList<int> Offsets, int Length, bool Truncated);

/// <summary>协议分区色带片段：<see cref="Start"/> / <see cref="Length"/> 是转储文本的字符区间。</summary>
/// <param name="Start">起始字符索引。</param>
/// <param name="Length">字符数（含同分区字节间的分隔空格）。</param>
/// <param name="Kind">分区类型。</param>
internal sealed record HexSegment(int Start, int Length, ByteRegionKind Kind);

/// <summary>选区备注标记片段：<see cref="Start"/> / <see cref="Length"/> 是转储文本的字符区间（行内加下划线用）。</summary>
/// <param name="Start">起始字符索引。</param>
/// <param name="Length">字符数（含同一备注内字节间的分隔空格）。</param>
internal sealed record HexMark(int Start, int Length);

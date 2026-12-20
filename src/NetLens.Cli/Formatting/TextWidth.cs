namespace NetLens.Cli.Formatting;

using System.Globalization;
using System.Text;

/// <summary>
/// 终端显示宽度工具：中文/全角字符按 2 列、组合字符按 0 列计算，
/// 解决 <c>string.PadRight</c> 按 <c>char</c> 计数导致的中英混排表格错位。
/// </summary>
public static class TextWidth
{
    /// <summary>计算字符串在等宽终端下的显示列宽。</summary>
    public static int Measure(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var width = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            width += RuneWidth(rune);
        }

        return width;
    }

    /// <summary>单个码点的显示列宽：0（控制/组合字符）、2（东亚宽字符与全角符号）或 1。</summary>
    public static int RuneWidth(Rune rune)
    {
        var value = rune.Value;
        if (value == 0)
        {
            return 0;
        }

        var category = Rune.GetUnicodeCategory(rune);
        if (category is UnicodeCategory.Control or UnicodeCategory.Format
            or UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark)
        {
            return 0;
        }

        return IsWide(value) ? 2 : 1;
    }

    /// <summary>右侧补空格到指定显示宽度；已超宽时原样返回（不截断，避免丢失数据）。</summary>
    public static string PadRight(string? text, int width)
    {
        var value = text ?? string.Empty;
        var padding = width - Measure(value);
        return padding > 0 ? value + new string(' ', padding) : value;
    }

    /// <summary>左侧补空格到指定显示宽度；已超宽时原样返回。</summary>
    public static string PadLeft(string? text, int width)
    {
        var value = text ?? string.Empty;
        var padding = width - Measure(value);
        return padding > 0 ? new string(' ', padding) + value : value;
    }

    /// <summary>截断到指定显示宽度（超宽时保留前段并追加省略号，宽字符不会被截半）；未超宽原样返回。</summary>
    public static string Truncate(string? text, int maxWidth)
    {
        var value = text ?? string.Empty;
        if (maxWidth <= 0 || Measure(value) <= maxWidth)
        {
            return value;
        }

        var builder = new StringBuilder();
        var width = 0;
        foreach (var rune in value.EnumerateRunes())
        {
            var next = width + RuneWidth(rune);
            if (next > maxWidth - 1)
            {
                break;
            }

            builder.Append(rune.ToString());
            width = next;
        }

        return builder.Append('…').ToString();
    }

    private static bool IsWide(int codePoint) =>
        codePoint is >= 0x1100 and <= 0x115F // 谚文字母（Jamo）
            or 0x2329 or 0x232A // 尖括号（东亚宽度 W）
            or >= 0x2E80 and <= 0x303E // CJK 部首、符号与标点（不含 0x303F）
            or >= 0x3041 and <= 0x33FF // 假名、注音、CJK 兼容
            or >= 0x3400 and <= 0x4DBF // CJK 扩展 A
            or >= 0x4E00 and <= 0x9FFF // CJK 统一表意文字
            or >= 0xA000 and <= 0xA4CF // 彝文
            or >= 0xA960 and <= 0xA97F // 谚文扩展 A
            or >= 0xAC00 and <= 0xD7A3 // 谚文音节
            or >= 0xF900 and <= 0xFAFF // CJK 兼容表意文字
            or >= 0xFE10 and <= 0xFE19 // 竖排标点
            or >= 0xFE30 and <= 0xFE6F // CJK 兼容形式与小型变体
            or >= 0xFF00 and <= 0xFF60 // 全角 ASCII 与标点
            or >= 0xFFE0 and <= 0xFFE6 // 全角货币符号
            or >= 0x1F300 and <= 0x1F64F // 常用 emoji
            or >= 0x1F900 and <= 0x1F9FF // 补充 emoji
            or >= 0x20000 and <= 0x3FFFD; // CJK 扩展 B 及以后

    /// <summary>以不变文化格式化整数（避免千分位与本地数字形状影响列宽）。</summary>
    public static string Invariant(long value) => value.ToString(CultureInfo.InvariantCulture);
}

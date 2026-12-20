namespace NetLens.Kernel.Primitives;

using NetLens.Kernel.Errors;

/// <summary>魔数/掩码匹配模式（如 <c>AA 55 ?? ?? 01</c>），<c>??</c> 表示任意字节。</summary>
public sealed class HexPattern
{
    private HexPattern(byte[] bytes, byte[] mask)
    {
        Bytes = bytes;
        Mask = mask;
    }

    /// <summary>期望字节（通配位置为 0）。</summary>
    public byte[] Bytes { get; }

    /// <summary>掩码：1 表示该位置必须匹配，0 表示通配。</summary>
    public byte[] Mask { get; }

    /// <summary>模式长度（字节）。</summary>
    public int Length => Bytes.Length;

    /// <summary>解析十六进制模式字符串；格式非法时抛 <see cref="NetLensException"/>。</summary>
    public static HexPattern Parse(string pattern)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);
        var tokens = pattern.Split([' ', '\t', '-', ':'], StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
        {
            throw Invalid("模式为空。");
        }

        var bytes = new byte[tokens.Length];
        var mask = new byte[tokens.Length];
        for (var i = 0; i < tokens.Length; i++)
        {
            var token = tokens[i];
            if (token is "??" or "**")
            {
                bytes[i] = 0;
                mask[i] = 0;
                continue;
            }

            if (token.Length != 2 || !byte.TryParse(token, System.Globalization.NumberStyles.HexNumber, null, out var value))
            {
                throw Invalid($"非法字节标记：{token}（应为两位十六进制或 ??）。");
            }

            bytes[i] = value;
            mask[i] = 0xFF;
        }

        return new HexPattern(bytes, mask);
    }

    /// <summary>判断数据起始位置是否匹配该模式。</summary>
    public bool Matches(ReadOnlySpan<byte> data)
    {
        if (data.Length < Bytes.Length)
        {
            return false;
        }

        for (var i = 0; i < Bytes.Length; i++)
        {
            if (Mask[i] != 0 && data[i] != Bytes[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>在数据中查找首个匹配位置；未找到返回 -1。</summary>
    public int IndexOf(ReadOnlySpan<byte> data)
    {
        var last = data.Length - Bytes.Length;
        for (var start = 0; start <= last; start++)
        {
            if (Matches(data.Slice(start)))
            {
                return start;
            }
        }

        return -1;
    }

    private static NetLensException Invalid(string message) =>
        new(new ErrorInfo(ErrorKind.Validation, "kernel.hex_pattern.invalid", message));
}

namespace NetLens.Modules.WeChat;

using NetLens.Kernel.WeChat;

/// <summary>包内条目路径校验：拒绝路径穿越、绝对路径、盘符、保留名与非法字符（命中即 <c>WX-3004</c>）。</summary>
public static class PackagePathGuard
{
    private const int MaxPathLength = 400;
    private const int MaxSegmentLength = 200;
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>校验并规范化条目名（统一为 <c>/</c> 分隔，不含前导分隔符）。</summary>
    /// <param name="name">包内条目名。</param>
    public static string Normalize(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new WxapkgException("WX-3004", "包内条目名为空。");
        }

        if (name.Length > MaxPathLength)
        {
            throw new WxapkgException("WX-3004", $"包内路径超长：{name.Length} 字符。");
        }

        var unified = name.Replace('\\', '/');
        if (unified.StartsWith('/') || unified.Contains(':'))
        {
            throw new WxapkgException("WX-3004", $"包内路径为绝对路径或含盘符：{name}");
        }

        var segments = unified.Split('/');
        foreach (var segment in segments)
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                throw new WxapkgException("WX-3004", $"包内路径含穿越或空段：{name}");
            }

            if (segment.Length > MaxSegmentLength)
            {
                throw new WxapkgException("WX-3004", $"包内路径段超长：{segment}");
            }

            if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new WxapkgException("WX-3004", $"包内路径含非法字符：{name}");
            }

            if (segment.EndsWith('.') || segment.EndsWith(' '))
            {
                throw new WxapkgException("WX-3004", $"包内路径段以点或空格结尾：{segment}");
            }

            if (ReservedNames.Contains(Path.GetFileNameWithoutExtension(segment)))
            {
                throw new WxapkgException("WX-3004", $"包内路径使用系统保留名：{segment}");
            }
        }

        return string.Join('/', segments);
    }

    /// <summary>把相对路径解析到根目录下，并复核结果仍在根内（防链接/拼接绕过）。</summary>
    /// <param name="root">目标根目录。</param>
    /// <param name="relativePath">已通过 <see cref="Normalize"/> 的相对路径。</param>
    public static string ResolveUnder(string root, string relativePath)
    {
        var normalizedRoot = Path.GetFullPath(root);
        var full = Path.GetFullPath(Path.Combine(normalizedRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var prefix = normalizedRoot.EndsWith(Path.DirectorySeparatorChar) ? normalizedRoot : normalizedRoot + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new WxapkgException("WX-3004", $"解包目标越界：{relativePath}");
        }

        return full;
    }
}

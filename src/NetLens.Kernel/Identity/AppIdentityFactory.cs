namespace NetLens.Kernel.Models;

using System.Globalization;
using System.Security.Cryptography;
using System.Text;

/// <summary>
/// 应用身份 <c>AppId</c> 的唯一生成入口（主文档 §21.2 / ArchTest 第 10 条）：
/// 有路径用 <c>win:path:&lt;sha256(小写规范化路径)[..16]&gt;</c>，无路径退化为 <c>win:name:&lt;小写名称&gt;</c>。
/// 显示名从不作为主键，避免同名程序互相串归属。
/// </summary>
public static class AppIdentityFactory
{
    /// <summary>按进程名与路径派生稳定 AppId。</summary>
    public static string Create(string? processName, string? path) =>
        TryNormalizePath(path) is { } normalizedPath
            ? CreateForPath(normalizedPath)
            : CreateForName(processName);

    /// <summary>按规范化完整路径派生 AppId（调用方保证已是绝对路径时更稳定）。</summary>
    public static string CreateForPath(string normalizedPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(normalizedPath);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath.Trim().ToLowerInvariant()));
        return $"win:path:{Convert.ToHexString(bytes.AsSpan(0, 8)).ToLowerInvariant()}";
    }

    /// <summary>按进程名派生 AppId（忽略大小写与 <c>.exe</c> 后缀）。</summary>
    public static string CreateForName(string? processName) =>
        $"win:name:{NormalizeName(processName)}";

    /// <summary>规范化进程名：去空白、去引号、去 <c>.exe</c> 后缀并转小写；空值归一为 <c>unknown</c>。</summary>
    public static string NormalizeName(string? name)
    {
        var text = (name ?? string.Empty).Trim().Trim('"');
        if (text.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            text = text[..^4];
        }

        text = text.Trim().ToLowerInvariant();
        return text.Length == 0 ? "unknown" : text;
    }

    /// <summary>把路径规范化为小写完整路径（非法路径返回 <c>null</c>，不抛异常）。</summary>
    /// <remarks>
    /// Windows 绝对路径（盘符 <c>X:\</c> 或 UNC <c>\\server\share</c>）按 Windows 词法规则规范化
    /// （统一反斜杠、折叠 <c>.</c>/<c>..</c>、去尾部分隔符并转小写），结果不依赖宿主操作系统——
    /// 在非 Windows 宿主上分析 Windows 进程路径时仍得到与 Windows 一致的 <c>win:path:</c> 身份；
    /// 其余路径交给 <see cref="Path.GetFullPath(string)"/> 规范化。
    /// </remarks>
    public static string? TryNormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var text = path.Trim().Trim('"');
        if (text.Length == 0)
        {
            return null;
        }

        if (IsWindowsAbsolutePath(text))
        {
            return NormalizeWindowsPath(text);
        }

        try
        {
            text = Path.GetFullPath(text);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            // 非法/不可规范化路径按“无路径”处理，改由名称派生身份。
            return null;
        }

        return text.ToLowerInvariant();
    }

    private static bool IsWindowsAbsolutePath(string text)
    {
        if (text.Length >= 3 && char.IsAsciiLetter(text[0]) && text[1] == ':' && (text[2] == '\\' || text[2] == '/'))
        {
            return true;
        }

        return text.Length >= 2 && ((text[0] == '\\' && text[1] == '\\') || (text[0] == '/' && text[1] == '/'));
    }

    private static string NormalizeWindowsPath(string text)
    {
        var unified = text.Replace('/', '\\');
        string root;
        string remainder;
        if (unified.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = unified[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2)
            {
                root = @"\\" + parts[0] + "\\" + parts[1];
                remainder = string.Join('\\', parts.Skip(2));
            }
            else
            {
                root = @"\\" + string.Join('\\', parts);
                remainder = string.Empty;
            }
        }
        else
        {
            root = unified[0] + ":";
            remainder = unified.Length > 2 ? unified[2..] : string.Empty;
        }

        var segments = new List<string>();
        foreach (var segment in remainder.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment == ".")
            {
                continue;
            }

            if (segment == "..")
            {
                if (segments.Count > 0)
                {
                    segments.RemoveAt(segments.Count - 1);
                }

                continue;
            }

            segments.Add(segment);
        }

        var normalized = segments.Count == 0
            ? root + "\\"
            : root + "\\" + string.Join('\\', segments);
        return normalized.ToLowerInvariant();
    }

    /// <summary>
    /// Windows 系统目录的规范化路径（<c>win:path:</c> 小写完整路径；用于判定进程是否位于系统目录）。
    /// 非 Windows 宿主（如 CI 的 Linux 运行器）没有系统目录时回退到默认安装目录 <c>C:\Windows</c>，
    /// 保证分析 Windows 进程快照时系统应用判定与 Windows 一致；无法规范化时返回 <c>null</c>。
    /// </summary>
    public static string? ResolveWindowsDirectory()
    {
        var directory = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Environment.GetEnvironmentVariable("SystemRoot") ?? Environment.GetEnvironmentVariable("windir") ?? string.Empty;
        }

        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = @"C:\Windows";
        }

        return TryNormalizePath(directory);
    }

    /// <summary>把 64 位文件时间（FILETIME，UTC）转换为 <see cref="DateTimeOffset"/>；非法值返回 <c>null</c>。</summary>
    public static DateTimeOffset? FromFileTimeUtc(long fileTime)
    {
        if (fileTime <= 0)
        {
            return null;
        }

        try
        {
            return new DateTimeOffset(DateTime.FromFileTimeUtc(fileTime));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>格式化 PID 的固定文化文本（避免本地化数字分隔符差异）。</summary>
    public static string FormatPid(int pid) => pid.ToString(CultureInfo.InvariantCulture);
}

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

namespace NetLens.Modules.TShark;

/// <summary>
/// tshark 可执行文件定位器：按“显式路径 → 环境变量 <c>NETLENS_TSHARK</c> → 额外搜索路径 → 常见安装目录 → PATH”
/// 顺序查找真实存在的可执行文件；找不到返回 <c>null</c>（调用方据此静默不注册兜底，不阻断主链路）。
/// </summary>
public sealed class TSharkLocator
{
    private const string ExecutableName = "tshark";
    private const string EnvironmentVariable = "NETLENS_TSHARK";

    /// <summary>构造定位器。</summary>
    /// <param name="extraSearchPaths">额外搜索路径（可为目录或完整可执行文件路径；缺省空）。</param>
    /// <param name="explicitPath">显式指定的 tshark 路径（优先级最高；缺省空）。</param>
    public TSharkLocator(IReadOnlyList<string>? extraSearchPaths = null, string? explicitPath = null)
    {
        ExtraSearchPaths = extraSearchPaths ?? Array.Empty<string>();
        ExplicitPath = explicitPath;
    }

    /// <summary>额外搜索路径（目录或完整文件路径）。</summary>
    public IReadOnlyList<string> ExtraSearchPaths { get; }

    /// <summary>显式指定的 tshark 路径。</summary>
    public string? ExplicitPath { get; }

    /// <summary>查找可执行文件；未找到返回 <c>null</c>。</summary>
    public string? Find()
    {
        if (TryExistingFile(ExplicitPath) is { } explicitHit)
        {
            return explicitHit;
        }

        if (TryExistingFile(Environment.GetEnvironmentVariable(EnvironmentVariable)) is { } envHit)
        {
            return envHit;
        }

        foreach (var search in ExtraSearchPaths)
        {
            if (TryExistingFile(search) is { } directHit)
            {
                return directHit;
            }

            if (TryInDirectory(search) is { } dirHit)
            {
                return dirHit;
            }
        }

        foreach (var directory in WellKnownDirectories())
        {
            if (TryInDirectory(directory) is { } knownHit)
            {
                return knownHit;
            }
        }

        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path))
        {
            return null;
        }

        foreach (var entry in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (TryInDirectory(entry.Trim('"')) is { } pathHit)
            {
                return pathHit;
            }
        }

        return null;
    }

    private static IEnumerable<string> WellKnownDirectories()
    {
        // 仅列 Wireshark 的常规安装位置；非 Windows 上这些目录不存在时自然跳过。
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (!string.IsNullOrEmpty(programFiles))
        {
            yield return Path.Combine(programFiles, "Wireshark");
        }

        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (!string.IsNullOrEmpty(programFilesX86))
        {
            yield return Path.Combine(programFilesX86, "Wireshark");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrEmpty(localAppData))
        {
            yield return Path.Combine(localAppData, "Programs", "Wireshark");
        }
    }

    private static string? TryInDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            return null;
        }

        // Windows 优先 .exe；同时探测无扩展名（便于测试与类 Unix 环境）。
        foreach (var name in CandidateNames())
        {
            if (TryExistingFile(Path.Combine(directory, name)) is { } hit)
            {
                return hit;
            }
        }

        return null;
    }

    private static IEnumerable<string> CandidateNames()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return ExecutableName + ".exe";
        }

        yield return ExecutableName;
    }

    private static string? TryExistingFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        try
        {
            var full = Path.GetFullPath(path.Trim().Trim('"'));
            return File.Exists(full) ? full : null;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            // 非法路径条目（如 PATH 中的异常字符）直接跳过，不中断后续搜索。
            return null;
        }
    }
}

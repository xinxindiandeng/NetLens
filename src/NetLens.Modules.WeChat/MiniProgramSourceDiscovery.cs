namespace NetLens.Modules.WeChat;

using NetLens.Kernel.WeChat;

/// <summary>本地小程序包候选（F318）：路径 + 从路径推断的 appid / 版本 + 格式。</summary>
/// <param name="Path">包文件绝对路径（只读引用，不复制）。</param>
/// <param name="AppId">路径中推断出的 appid（没有则空）。</param>
/// <param name="Version">appid 之后的纯数字目录（没有则空）。</param>
/// <param name="SizeBytes">字节数。</param>
/// <param name="ModifiedAt">最后修改时间（UTC）。</param>
/// <param name="Format">文件头探测出的格式。</param>
public sealed record MiniProgramSourceCandidate(
    string Path,
    string? AppId,
    int? Version,
    long SizeBytes,
    DateTimeOffset ModifiedAt,
    WxapkgFormatKind Format);

/// <summary>
/// 小程序包来源发现（F318）：在给定根目录下找 <c>*.wxapkg</c> 并按路径推断 appid / 版本。
/// 只读扫描、不复制、不写微信目录；默认根目录只是「常见位置猜测」，其余由调用方指定。
/// </summary>
public static class MiniProgramSourceDiscovery
{
    private const int MaxDepth = 6;
    private const int DefaultMaxFiles = 200;

    /// <summary>常见的小程序包位置（存在才返回）：3.x <c>WeChat Files\Applet</c> 与 4.x <c>xwechat_files\Applet</c>。</summary>
    public static IReadOnlyList<string> DefaultRoots()
    {
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        if (string.IsNullOrEmpty(documents))
        {
            return [];
        }

        return new[]
            {
                Path.Combine(documents, "WeChat Files", "Applet"),
                Path.Combine(documents, "xwechat_files", "Applet"),
            }
            .Where(Directory.Exists)
            .ToArray();
    }

    /// <summary>扫描根目录下的包文件（按修改时间从新到旧，最多 <paramref name="maxFiles"/> 个）。</summary>
    /// <param name="roots">根目录集合（不存在或不可读的跳过）。</param>
    /// <param name="maxFiles">返回上限（≤0 用默认 200）。</param>
    /// <param name="ct">取消令牌。</param>
    public static IReadOnlyList<MiniProgramSourceCandidate> Discover(
        IEnumerable<string> roots,
        int maxFiles = DefaultMaxFiles,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        var limit = maxFiles > 0 ? maxFiles : DefaultMaxFiles;
        var handler = new WxapkgFormatHandler();
        var found = new List<MiniProgramSourceCandidate>();
        foreach (var file in roots.Where(Directory.Exists).SelectMany(root => Enumerate(root, ct)))
        {
            ct.ThrowIfCancellationRequested();
            var candidate = Inspect(file, handler);
            if (candidate is not null)
            {
                found.Add(candidate);
            }
        }

        return found
            .OrderByDescending(item => item.ModifiedAt)
            .Take(limit)
            .ToArray();
    }

    private static IEnumerable<string> Enumerate(string root, CancellationToken ct)
    {
        var pending = new Queue<(string Directory, int Depth)>();
        pending.Enqueue((root, 0));
        while (pending.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var (directory, depth) = pending.Dequeue();
            string[] files;
            string[] subdirectories;
            try
            {
                files = Directory.GetFiles(directory, "*.wxapkg");
                subdirectories = depth >= MaxDepth ? [] : Directory.GetDirectories(directory);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // 无权限或正被微信写入的目录直接跳过，不中断整体扫描。
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }

            foreach (var subdirectory in subdirectories)
            {
                pending.Enqueue((subdirectory, depth + 1));
            }
        }
    }

    private static MiniProgramSourceCandidate? Inspect(string path, WxapkgFormatHandler handler)
    {
        try
        {
            var info = new FileInfo(path);
            var head = new byte[14];
            var read = 0;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                read = stream.Read(head, 0, head.Length);
            }

            var (appId, version) = InferFromPath(path);
            return new MiniProgramSourceCandidate(
                info.FullName,
                appId,
                version,
                info.Length,
                info.LastWriteTimeUtc,
                handler.Detect(head.AsSpan(0, read), path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>从路径里推断 appid 与紧随其后的纯数字版本目录。</summary>
    private static (string? AppId, int? Version) InferFromPath(string path)
    {
        var segments = Path.GetDirectoryName(Path.GetFullPath(path))?.Split(Path.DirectorySeparatorChar) ?? [];
        for (var index = 0; index < segments.Length; index++)
        {
            if (!V1MmwxDecryptor.LooksLikeAppId(segments[index]))
            {
                continue;
            }

            var version = index + 1 < segments.Length && int.TryParse(segments[index + 1], out var parsed) ? parsed : (int?)null;
            return (segments[index], version);
        }

        return (null, null);
    }
}

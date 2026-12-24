namespace NetLens.Modules.WeChat;

using System.Security.Cryptography;
using System.Text.Json;
using NetLens.Kernel.WeChat;

/// <summary>
/// 安全解包：先写 <c>{outputDir}.tmp</c> 暂存目录，全部成功后原子改名；失败清理暂存目录（不留半成品）。
/// 产物只写调用方给定的用户工作区目录，绝不写回微信目录，也不提供重打包入口。
/// </summary>
public static class WxapkgExtractor
{
    /// <summary>解包到目录。</summary>
    /// <param name="packageId">包标识（写入清单）。</param>
    /// <param name="archive">已解析的明文包。</param>
    /// <param name="outputDir">产物目录。</param>
    /// <param name="decrypted">是否经过解密。</param>
    /// <param name="appId">appid（可空，写入清单）。</param>
    /// <param name="options">解包选项。</param>
    /// <param name="ct">取消令牌。</param>
    public static UnpackResult Extract(
        string packageId,
        WxapkgArchive archive,
        string outputDir,
        bool decrypted,
        string? appId,
        UnpackOptions options,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(options);
        var staging = outputDir + ".tmp";
        if (Directory.Exists(outputDir))
        {
            if (!options.Overwrite)
            {
                throw new WxapkgException("WX-3005", $"产物目录已存在：{outputDir}");
            }

            Directory.Delete(outputDir, recursive: true);
        }

        if (Directory.Exists(staging))
        {
            Directory.Delete(staging, recursive: true);
        }

        Directory.CreateDirectory(staging);
        var warnings = new List<string>();
        var files = new List<(string Path, long Size, string Sha256)>(archive.Entries.Count);
        long totalBytes = 0;
        try
        {
            foreach (var entry in archive.Entries)
            {
                ct.ThrowIfCancellationRequested();
                var relative = PackagePathGuard.Normalize(entry.Name);
                var target = PackagePathGuard.ResolveUnder(staging, relative);
                var directory = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var payload = archive.Data.Slice(entry.Offset, entry.Size);
                using (var file = File.Create(target))
                {
                    file.Write(payload.Span);
                }

                var sha = Convert.ToHexStringLower(SHA256.HashData(payload.Span));
                files.Add((relative, entry.Size, sha));
                totalBytes += entry.Size;
                if (entry.Kind == MiniProgramFileKind.Other)
                {
                    warnings.Add($"未识别的文件类型：{relative}");
                }
            }

            var manifestPath = Path.Combine(staging, "manifest.json");
            WriteManifest(manifestPath, packageId, appId, decrypted, files, totalBytes);
            Directory.Move(staging, outputDir);
            return new UnpackResult(
                packageId,
                outputDir,
                files.Count,
                totalBytes,
                decrypted,
                warnings,
                Path.Combine(outputDir, "manifest.json"));
        }
        catch
        {
            TryDelete(staging);
            TryDelete(outputDir);
            throw;
        }
    }

    private static void WriteManifest(
        string path,
        string packageId,
        string? appId,
        bool decrypted,
        List<(string Path, long Size, string Sha256)> files,
        long totalBytes)
    {
        using var stream = File.Create(path);
        using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteString("packageId", packageId);
        if (appId is not null)
        {
            writer.WriteString("appId", appId);
        }

        writer.WriteBoolean("decrypted", decrypted);
        writer.WriteNumber("fileCount", files.Count);
        writer.WriteNumber("totalBytes", totalBytes);
        writer.WriteStartArray("files");
        foreach (var (filePath, size, sha) in files)
        {
            writer.WriteStartObject();
            writer.WriteString("path", filePath);
            writer.WriteNumber("size", size);
            writer.WriteString("sha256", sha);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void TryDelete(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // 清理失败不掩盖原始错误（下次导入按覆盖语义重建）。
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

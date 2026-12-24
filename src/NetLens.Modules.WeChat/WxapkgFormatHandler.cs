namespace NetLens.Modules.WeChat;

using NetLens.Kernel.WeChat;

/// <summary>
/// 包格式处理器：探测（<c>0xBE</c> / <c>V1MMWX</c>）→ 解密（按画像）→ 解析 → 安全解包。
/// 只读源文件；解密只在内存完成，失败保留原包并返回 <c>WX-3002/3003/3004/3005</c>。
/// </summary>
public sealed class WxapkgFormatHandler : IPackageFormatHandler
{
    private const string Magic = "V1MMWX";
    private const long MaxSourceBytes = 256L * 1024 * 1024;

    /// <inheritdoc />
    public WxapkgFormatKind Detect(ReadOnlySpan<byte> head, string? fileName)
    {
        if (head.Length >= Magic.Length && head[..Magic.Length].SequenceEqual("V1MMWX"u8))
        {
            return WxapkgFormatKind.V1Mmwx;
        }

        if (head.Length >= 14 && head[0] == 0xBE && head[13] == 0xED)
        {
            return WxapkgFormatKind.PlainWxapkg;
        }

        _ = fileName;
        return WxapkgFormatKind.Unknown;
    }

    /// <inheritdoc />
    public async Task<UnpackResult> UnpackAsync(
        string sourcePath,
        string outputDir,
        string packageId,
        UnpackOptions options,
        WxapkgFormatProfile? profile,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!File.Exists(sourcePath))
        {
            throw new WxapkgException("WX-2003", $"源包不存在：{sourcePath}");
        }

        var info = new FileInfo(sourcePath);
        if (info.Length > MaxSourceBytes)
        {
            throw new WxapkgException("WX-3005", $"源包超过上限：{info.Length} 字节（上限 {MaxSourceBytes}）。");
        }

        var bytes = await File.ReadAllBytesAsync(sourcePath, ct).ConfigureAwait(false);
        var effectiveProfile = ResolveProfile(options.ProfileId, profile);
        var kind = Detect(bytes, sourcePath);
        if (kind == WxapkgFormatKind.Unknown)
        {
            throw new WxapkgException("WX-3003", "无法识别的包格式（既非明文 wxapkg 也非 V1MMWX）。");
        }

        byte[] plain;
        var decrypted = false;
        if (kind == WxapkgFormatKind.V1Mmwx)
        {
            if (!options.AutoDecrypt)
            {
                throw new WxapkgException("WX-3002", "这是 V1MMWX 加密包，但当前关闭了自动解密。");
            }

            var appId = string.IsNullOrWhiteSpace(options.AppId) ? InferAppId(sourcePath) : options.AppId;
            plain = V1MmwxDecryptor.Decrypt(bytes, appId, effectiveProfile);
            decrypted = true;
            options = options with { AppId = appId };
        }
        else
        {
            plain = bytes;
        }

        var archive = WxapkgReader.Read(plain, options);
        return WxapkgExtractor.Extract(packageId, archive, outputDir, decrypted, options.AppId, options, ct);
    }

    /// <summary>解析并校验画像：<see cref="UnpackOptions.ProfileId"/> 优先于入参；未知标识或参数不合法抛 <c>WX-3003</c>。</summary>
    /// <param name="profileId">选项里的画像标识。</param>
    /// <param name="profile">调用方显式传入的画像（可空 = 内置默认）。</param>
    private static WxapkgFormatProfile? ResolveProfile(string? profileId, WxapkgFormatProfile? profile)
    {
        var effective = string.IsNullOrWhiteSpace(profileId)
            ? profile
            : WxapkgFormatProfiles.Find(profileId) ?? throw new WxapkgException("WX-3003", $"未知格式画像：{profileId}");
        if (effective is null)
        {
            return null;
        }

        var errors = WxapkgFormatProfiles.Validate(effective);
        if (errors.Count > 0)
        {
            throw new WxapkgException("WX-3003", $"格式画像 {effective.ProfileId} 参数不合法：{string.Join("；", errors)}");
        }

        return effective;
    }

    /// <summary>从 <c>.../packages/{appid}/{n}/...</c> 形态的路径推断 appid；不符合形态返回 <c>null</c>（要求手输）。</summary>
    /// <param name="sourcePath">源包路径。</param>
    public static string? InferAppId(string sourcePath)
    {
        foreach (var segment in Path.GetDirectoryName(Path.GetFullPath(sourcePath))?.Split(Path.DirectorySeparatorChar) ?? [])
        {
            if (V1MmwxDecryptor.LooksLikeAppId(segment))
            {
                return segment;
            }
        }

        return null;
    }
}

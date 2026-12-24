namespace NetLens.Kernel.WeChat;

/// <summary>小程序包格式。</summary>
public enum WxapkgFormatKind
{
    /// <summary>无法识别。</summary>
    Unknown,

    /// <summary>明文 <c>wxapkg</c>（首字节 <c>0xBE</c>）。</summary>
    PlainWxapkg,

    /// <summary>PC 微信加密包（首 6 字节 <c>V1MMWX</c>）。</summary>
    V1Mmwx,

    /// <summary>微信开发者工具工程目录。</summary>
    DevToolsProject,
}

/// <summary>包内文件类型（只用于展示与解码选择，不影响解包结果）。</summary>
public enum MiniProgramFileKind
{
    /// <summary>其它。</summary>
    Other,

    /// <summary>JavaScript。</summary>
    JavaScript,

    /// <summary>JSON。</summary>
    Json,

    /// <summary>WXML 模板。</summary>
    Wxml,

    /// <summary>WXSS 样式。</summary>
    Wxss,

    /// <summary>WXS 脚本。</summary>
    Wxs,

    /// <summary>Source Map。</summary>
    SourceMap,

    /// <summary>WASM 模块。</summary>
    Wasm,

    /// <summary>图片。</summary>
    Image,

    /// <summary>音视频。</summary>
    Media,

    /// <summary>字体。</summary>
    Font,
}

/// <summary>包状态（与文档一致的字符串取值：Discovered / Decrypting / Unpacked / Failed / Unsupported）。</summary>
public static class MiniProgramPackageStatus
{
    /// <summary>已发现/已导入，未解包。</summary>
    public const string Discovered = "Discovered";

    /// <summary>正在解密/解包。</summary>
    public const string Decrypting = "Decrypting";

    /// <summary>已解包。</summary>
    public const string Unpacked = "Unpacked";

    /// <summary>失败。</summary>
    public const string Failed = "Failed";

    /// <summary>当前版本不支持。</summary>
    public const string Unsupported = "Unsupported";
}

/// <summary>解密/格式画像（参数集中定义，避免魔法数字散落）。</summary>
/// <param name="ProfileId">画像标识（如 <c>v1mmwx-v1</c>）。</param>
/// <param name="Kind">适用格式。</param>
/// <param name="Magic">文件魔数。</param>
/// <param name="HeaderBytes">明文文件头长度（默认 14）。</param>
/// <param name="Kdf">密钥派生算法名。</param>
/// <param name="Salt">PBKDF2 盐。</param>
/// <param name="Iterations">PBKDF2 迭代次数。</param>
/// <param name="KeyBytes">PBKDF2 输出字节数。</param>
/// <param name="Iv">AES-CBC IV（ASCII）。</param>
/// <param name="AesBytes">头部 AES 密文字节数。</param>
/// <param name="XorKeyChar">主体 XOR 的备用键字符（无法从 appid 推导时使用）。</param>
/// <param name="Verified">是否已由社区多工具交叉验证。</param>
public sealed record WxapkgFormatProfile(
    string ProfileId,
    WxapkgFormatKind Kind,
    string? Magic = null,
    int HeaderBytes = 14,
    string? Kdf = null,
    string? Salt = null,
    int Iterations = 0,
    int KeyBytes = 0,
    string? Iv = null,
    int AesBytes = 0,
    char? XorKeyChar = null,
    bool Verified = false);

/// <summary>明文 <c>wxapkg</c> 头部（14 字节文件头 + 索引区计数）。</summary>
/// <param name="Version">版本号。</param>
/// <param name="IndexSize">索引区字节数。</param>
/// <param name="DataSize">数据区字节数。</param>
/// <param name="FileCount">文件总数。</param>
/// <param name="TotalLength">文件总长度（头 + 索引 + 数据）。</param>
public sealed record WxapkgHeader(int Version, int IndexSize, int DataSize, int FileCount, long TotalLength);

/// <summary>包内条目（偏移相对于数据区起点）。</summary>
/// <param name="Name">条目名（原始，可能含路径分隔符）。</param>
/// <param name="Offset">数据区偏移。</param>
/// <param name="Size">字节数。</param>
/// <param name="Kind">文件类型。</param>
public sealed record WxapkgEntry(string Name, int Offset, int Size, MiniProgramFileKind Kind);

/// <summary>小程序包记录（元数据唯一事实源在 <c>IWeChatPackageStore</c>）。</summary>
/// <param name="Id">包标识（来源路径哈希，稳定）。</param>
/// <param name="SourcePath">源文件路径。</param>
/// <param name="SourceKind">来源种类（<c>local-applet</c> / <c>manual</c> 等）。</param>
/// <param name="Format">格式。</param>
/// <param name="SizeBytes">源文件字节数。</param>
/// <param name="ModifiedAt">源文件修改时间。</param>
/// <param name="Status">状态，见 <see cref="MiniProgramPackageStatus"/>。</param>
/// <param name="AppId">小程序 appid（可空，加密包必需）。</param>
/// <param name="Version">小程序版本。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="ErrorCode">失败事件码（<c>WX-*</c>）。</param>
/// <param name="OutputDir">解包产物目录。</param>
/// <param name="FileCount">已解包文件数。</param>
public sealed record MiniProgramPackage(
    string Id,
    string SourcePath,
    string SourceKind,
    WxapkgFormatKind Format,
    long SizeBytes,
    DateTimeOffset ModifiedAt,
    string Status,
    string? AppId = null,
    string? Version = null,
    string? DisplayName = null,
    string? ErrorCode = null,
    string? OutputDir = null,
    int? FileCount = null);

/// <summary>解包选项（安全上限在 <c>WxapkgReader</c> 统一校验）。</summary>
/// <param name="AutoDecrypt">遇到 <c>V1MMWX</c> 自动解密。</param>
/// <param name="AppId">显式 appid（加密包必需，缺失时尝试从目录名推断）。</param>
/// <param name="MaxEntries">条目数上限。</param>
/// <param name="MaxFileBytes">单文件字节上限。</param>
/// <param name="MaxTotalBytes">解包总字节上限。</param>
/// <param name="MaxCompressionRatio">压缩比上限（本格式无压缩，仅作配置保留）。</param>
/// <param name="Overwrite">产物目录已存在时是否覆盖。</param>
/// <param name="ProfileId">格式画像标识（可空 = 用内置 <c>v1mmwx-v1</c>；未知标识按 <c>WX-3003</c> 拒绝）。</param>
public sealed record UnpackOptions(
    bool AutoDecrypt = true,
    string? AppId = null,
    int MaxEntries = 5000,
    long MaxFileBytes = 64L * 1024 * 1024,
    long MaxTotalBytes = 512L * 1024 * 1024,
    double MaxCompressionRatio = 100,
    bool Overwrite = false,
    string? ProfileId = null);

/// <summary>解包产物清单（<c>manifest.json</c>，由 <c>WxapkgExtractor</c> 写入，只读解析）。</summary>
/// <param name="PackageId">包标识。</param>
/// <param name="AppId">appid（可空）。</param>
/// <param name="Decrypted">是否经过解密。</param>
/// <param name="FileCount">文件数。</param>
/// <param name="TotalBytes">总字节数。</param>
/// <param name="Files">文件条目。</param>
public sealed record MiniProgramManifest(
    string PackageId,
    string? AppId,
    bool Decrypted,
    int FileCount,
    long TotalBytes,
    List<MiniProgramManifestFile> Files);

/// <summary>产物清单条目（相对路径 + 字节数 + SHA-256）。</summary>
/// <param name="Path">相对路径（已规范化，<c>/</c> 分隔）。</param>
/// <param name="Size">字节数。</param>
/// <param name="Sha256">SHA-256（小写十六进制）。</param>
public sealed record MiniProgramManifestFile(string Path, long Size, string Sha256);

/// <summary>包内文件内容读取结果（文本按严格 UTF-8 解码，非法 UTF-8 视为二进制）。</summary>
/// <param name="RelativePath">相对路径。</param>
/// <param name="Kind">文件类型。</param>
/// <param name="IsText">是否可按文本呈现。</param>
/// <param name="Text">文本内容（二进制时为空串）。</param>
/// <param name="Truncated">是否因读取上限被截断。</param>
/// <param name="SizeBytes">文件完整字节数。</param>
/// <param name="Sha256">清单中的 SHA-256。</param>
public sealed record MiniProgramFileContent(
    string RelativePath,
    MiniProgramFileKind Kind,
    bool IsText,
    string Text,
    bool Truncated,
    long SizeBytes,
    string Sha256);

/// <summary>代码解码结果（F322：只做文本级格式化，不执行、不反编译、不改语义）。</summary>
/// <param name="RelativePath">相对路径。</param>
/// <param name="Kind">文件类型。</param>
/// <param name="Text">解码后的文本（二进制为空串）。</param>
/// <param name="Formatted">是否实际做了格式化（未格式化时等于原文）。</param>
/// <param name="Truncated">是否因输出上限被截断。</param>
/// <param name="Notice">降级/说明（可空，中文）。</param>
public sealed record MiniProgramDecodedText(
    string RelativePath,
    MiniProgramFileKind Kind,
    string Text,
    bool Formatted,
    bool Truncated,
    string? Notice);

/// <summary>包保留策略（F329）：按修改时间从新到旧保留，超出数量或超龄的包被清理。</summary>
/// <param name="MaxPackages">最大保留数量（≤0 不按数量限制）。</param>
/// <param name="MaxAgeDays">最大保留天数（≤0 不按时间限制）。</param>
public sealed record MiniProgramRetentionPolicy(int MaxPackages = 20, int MaxAgeDays = 0);

/// <summary>按扩展名判定包内文件类型（展示/解码选择用；不依赖模块实现）。</summary>
public static class MiniProgramFileKinds
{
    /// <summary>按扩展名判定文件类型。</summary>
    /// <param name="path">条目相对路径。</param>
    public static MiniProgramFileKind Classify(string path)
    {
        var extension = Path.GetExtension(path).ToLowerInvariant();
        return extension switch
        {
            ".js" => MiniProgramFileKind.JavaScript,
            ".json" => MiniProgramFileKind.Json,
            ".wxml" => MiniProgramFileKind.Wxml,
            ".wxss" => MiniProgramFileKind.Wxss,
            ".wxs" => MiniProgramFileKind.Wxs,
            ".map" => MiniProgramFileKind.SourceMap,
            ".wasm" => MiniProgramFileKind.Wasm,
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".ico" => MiniProgramFileKind.Image,
            ".mp3" or ".mp4" or ".wav" or ".m4a" or ".aac" or ".ogg" => MiniProgramFileKind.Media,
            ".ttf" or ".otf" or ".woff" or ".woff2" => MiniProgramFileKind.Font,
            _ => MiniProgramFileKind.Other,
        };
    }
}

/// <summary>解包结果。</summary>
/// <param name="PackageId">包标识。</param>
/// <param name="OutputDir">产物目录。</param>
/// <param name="FileCount">文件数。</param>
/// <param name="TotalBytes">总字节数。</param>
/// <param name="Decrypted">是否经过解密。</param>
/// <param name="Warnings">降级/提示。</param>
/// <param name="ManifestPath">清单路径。</param>
public sealed record UnpackResult(
    string PackageId,
    string OutputDir,
    int FileCount,
    long TotalBytes,
    bool Decrypted,
    IReadOnlyList<string> Warnings,
    string ManifestPath);

/// <summary>小程序包处理失败（<see cref="Code"/> 为 <c>WX-*</c> 事件码）。</summary>
public sealed class WxapkgException : Exception
{
    /// <summary>构造异常。</summary>
    /// <param name="code">事件码。</param>
    /// <param name="message">中文原因。</param>
    public WxapkgException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    /// <summary>事件码（<c>WX-*</c>）。</summary>
    public string Code { get; }
}

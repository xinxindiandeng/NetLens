namespace NetLens.Kernel.WeChat;

/// <summary>小程序包格式处理器：探测格式 → （按需解密）→ 解析 → 安全解包。</summary>
public interface IPackageFormatHandler
{
    /// <summary>按文件头与文件名探测格式（只读，不解密）。</summary>
    /// <param name="head">文件头（建议 ≥ 64 字节）。</param>
    /// <param name="fileName">文件名（可空）。</param>
    WxapkgFormatKind Detect(ReadOnlySpan<byte> head, string? fileName);

    /// <summary>解密（如需）并解包到 <paramref name="outputDir"/>；失败时清理半成品并抛 <see cref="WxapkgException"/>。</summary>
    /// <param name="sourcePath">源包路径（只读）。</param>
    /// <param name="outputDir">产物目录（由服务给定，位于用户工作区）。</param>
    /// <param name="packageId">包标识。</param>
    /// <param name="options">解包选项。</param>
    /// <param name="profile">手动画像覆盖（可空，默认 <c>v1mmwx-v1</c>）。</param>
    /// <param name="ct">取消令牌。</param>
    Task<UnpackResult> UnpackAsync(
        string sourcePath,
        string outputDir,
        string packageId,
        UnpackOptions options,
        WxapkgFormatProfile? profile,
        CancellationToken ct);
}

/// <summary>小程序包元数据/产物记录的单一事实源。</summary>
public interface IWeChatPackageStore
{
    /// <summary>新增或覆盖一条包记录。</summary>
    /// <param name="package">包记录。</param>
    /// <param name="ct">取消令牌。</param>
    Task UpsertAsync(MiniProgramPackage package, CancellationToken ct);

    /// <summary>列出全部包记录（按修改时间倒序）。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<IReadOnlyList<MiniProgramPackage>> ListAsync(CancellationToken ct);

    /// <summary>按标识取包记录。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    Task<MiniProgramPackage?> GetAsync(string packageId, CancellationToken ct);

    /// <summary>删除包记录（产物目录由服务清理）。</summary>
    /// <param name="packageId">包标识。</param>
    /// <param name="ct">取消令牌。</param>
    Task DeleteAsync(string packageId, CancellationToken ct);
}

/// <summary>微信/小程序合规门禁：未确认授权前不采集、不解包。</summary>
public interface IWeChatComplianceGate
{
    /// <summary>是否已确认授权。</summary>
    bool IsAccepted { get; }

    /// <summary>确认授权（幂等）。</summary>
    /// <param name="ct">取消令牌。</param>
    Task AcceptAsync(CancellationToken ct);

    /// <summary>撤回授权。</summary>
    /// <param name="ct">取消令牌。</param>
    Task RevokeAsync(CancellationToken ct);
}

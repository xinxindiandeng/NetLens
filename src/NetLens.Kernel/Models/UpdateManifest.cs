namespace NetLens.Kernel.Models;

/// <summary>更新清单（签名覆盖去除 <see cref="SignatureBase64"/> 后的规范化 JSON；主文档 §3.8.1）。</summary>
/// <param name="SchemaVersion">清单 schema 版本。</param>
/// <param name="Version">目标版本。</param>
/// <param name="MinHostVersion">最低兼容宿主版本。</param>
/// <param name="Channel">发布渠道。</param>
/// <param name="PublishedAt">发布时间。</param>
/// <param name="Components">组件条目。</param>
/// <param name="Files">文件条目。</param>
/// <param name="SignatureKeyId">签名密钥 ID（可空）。</param>
/// <param name="SignatureBase64">签名（Base64，可空）。</param>
/// <param name="NotesUrl">发布说明地址（可空）。</param>
public sealed record UpdateManifest(
    string SchemaVersion,
    SemanticVersion Version,
    SemanticVersion MinHostVersion,
    ReleaseChannel Channel,
    DateTimeOffset PublishedAt,
    IReadOnlyList<UpdateComponentEntry> Components,
    IReadOnlyList<UpdateFileEntry> Files,
    string? SignatureKeyId = null,
    string? SignatureBase64 = null,
    string? NotesUrl = null)
{
    /// <summary>判断宿主版本是否满足最低兼容版本（<c>MinHostVersion ≤ hostVersion</c>）。</summary>
    /// <param name="hostVersion">宿主版本。</param>
    public bool IsCompatibleWith(SemanticVersion hostVersion) => MinHostVersion.CompareTo(hostVersion) <= 0;
}

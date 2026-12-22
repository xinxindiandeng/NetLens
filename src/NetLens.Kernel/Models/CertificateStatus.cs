namespace NetLens.Kernel.Models;

/// <summary>根 CA 与证书信任状态投影（不包含私钥材料）。</summary>
/// <param name="RootExists">根证书是否已创建/可加载。</param>
/// <param name="Trusted">根证书是否已被当前用户系统信任库信任。</param>
/// <param name="Subject">根证书主题。</param>
/// <param name="Thumbprint">根证书 SHA-1 指纹。</param>
/// <param name="NotBefore">根证书生效时间。</param>
/// <param name="NotAfter">根证书过期时间。</param>
/// <param name="ExportPath">导出的根证书 PEM 路径（如已导出）。</param>
/// <param name="Warning">信任或安装降级说明。</param>
public sealed record CertificateStatus(
    bool RootExists,
    bool Trusted,
    string? Subject,
    string? Thumbprint,
    DateTimeOffset? NotBefore,
    DateTimeOffset? NotAfter,
    string? ExportPath,
    string? Warning = null);

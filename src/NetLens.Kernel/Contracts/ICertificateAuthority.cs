namespace NetLens.Kernel.Contracts;

using System.Security.Cryptography.X509Certificates;
using NetLens.Kernel.Models;

/// <summary>证书颁发机构契约：根 CA 生成/加载、主机证书签发、信任检测与根证书导出。</summary>
public interface ICertificateAuthority
{
    /// <summary>确保根 CA 存在并返回（首次调用生成并落盘；不导出私钥）。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<X509Certificate2> EnsureRootAsync(CancellationToken ct);

    /// <summary>用根 CA 为指定主机签发服务器证书（含 DNS 主体备用名）。</summary>
    /// <param name="host">主机名（域名或 IP 文本）。</param>
    /// <param name="notBefore">生效时间。</param>
    /// <param name="notAfter">过期时间。</param>
    X509Certificate2 IssueHostCertificate(string host, DateTimeOffset notBefore, DateTimeOffset notAfter);

    /// <summary>尝试把根证书安装到系统信任库；未实现时返回 <see cref="CertificateInstallResult.Installed"/> 为 <c>false</c> 及指引。</summary>
    /// <param name="machineScope"><c>true</c> 为本机范围，否则当前用户。</param>
    /// <param name="ct">取消令牌。</param>
    Task<CertificateInstallResult> InstallRootAsync(bool machineScope, CancellationToken ct);

    /// <summary>根证书是否已被当前用户信任库信任（只读检测）。</summary>
    bool IsRootTrusted();

    /// <summary>导出根证书公开 PEM（不含私钥）。</summary>
    string ExportRootPem();
}

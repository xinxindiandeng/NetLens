namespace NetLens.Kernel.Models;

/// <summary>根证书安装结果（不抛异常，失败原因由 <see cref="Message"/> 说明）。</summary>
/// <param name="Installed">是否已安装到系统信任库。</param>
/// <param name="MachineScope"><c>true</c> 表示本机（LocalMachine），<c>false</c> 表示当前用户。</param>
/// <param name="Thumbprint">根证书指纹。</param>
/// <param name="Message">失败原因或后续指引。</param>
public sealed record CertificateInstallResult(
    bool Installed,
    bool MachineScope,
    string? Thumbprint,
    string? Message = null);

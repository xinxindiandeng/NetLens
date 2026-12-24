namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Proxy;

/// <summary>用例：查看或安装根 CA（HTTPS 解密前提），供 CLI <c>cert</c> 与界面「安装根证书」调用。</summary>
public sealed class EnsureCertificateUseCase
{
    private readonly ProxyService? _proxy;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="proxy">代理服务（宿主未提供时为 <c>null</c>，执行返回结构化 <see cref="ErrorKind.Unsupported"/>）。</param>
    /// <param name="runner">用例执行器。</param>
    public EnsureCertificateUseCase(ProxyService? proxy, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(runner);
        _proxy = proxy;
        _runner = runner;
    }

    /// <summary>执行：<paramref name="install"/> 为 <c>true</c> 时在未受信任时安装根证书；给了 <paramref name="exportPath"/> 时导出 PEM，否则只报告状态。</summary>
    /// <param name="install">是否安装到系统信任库。</param>
    /// <param name="machineScope">安装范围：<c>true</c> 本机（通常需管理员），否则当前用户。</param>
    /// <param name="exportPath">根证书 PEM 导出路径（空则只报告状态）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<CertificateStatusDto>> ExecuteAsync(bool install, bool machineScope, string? exportPath, CancellationToken ct) =>
        _runner.RunAsync(
            "ensure-certificate",
            async token =>
            {
                if (_proxy is null)
                {
                    throw new NetLensException(new ErrorInfo(
                        ErrorKind.Unsupported,
                        "app.proxy.certificate_unsupported",
                        "当前宿主未提供代理服务，无法管理根证书。"));
                }

                var status = !string.IsNullOrWhiteSpace(exportPath)
                    ? await _proxy.ExportCertificateAsync(exportPath!, token).ConfigureAwait(false)
                    : install
                        ? await _proxy.EnsureCertificateAsync(machineScope, token).ConfigureAwait(false)
                        : await _proxy.GetCertificateStatusAsync(token).ConfigureAwait(false);
                return Result<CertificateStatusDto>.Success(new CertificateStatusDto(
                    status.Trusted,
                    status.Subject,
                    status.Thumbprint,
                    status.NotBefore,
                    status.NotAfter,
                    status.Warning,
                    status.ExportPath));
            },
            ct);
}

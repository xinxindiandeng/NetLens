namespace NetLens.Services.Proxy;

using System.Security.Cryptography.X509Certificates;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Proxy;

/// <summary>
/// 代理编排服务（主文档 §5 <c>ProxyService</c>）：组合 <see cref="IProxyServer"/>、<see cref="ICertificateAuthority"/>
/// 与 <see cref="ISystemProxy"/>，负责代理启停、根证书就绪/安装与系统代理开关/恢复。
/// 系统代理不受支持时由 <see cref="ISystemProxy"/> 返回结构化错误，不伪造成功；HTTPS 解密能力降级见代理状态提示。
/// </summary>
public sealed class ProxyService : IDisposable
{
    private readonly IProxyServer _server;
    private readonly ICertificateAuthority _certificates;
    private readonly ISystemProxy _systemProxy;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly ProxySessionRecorder? _recorder;
    private readonly ExchangeBatchPump? _pump;
    private readonly SemaphoreSlim _systemGate = new(1, 1);
    private SystemProxySnapshot? _systemSnapshot;

    /// <summary>构造代理服务。</summary>
    /// <param name="server">代理服务器契约。</param>
    /// <param name="certificates">证书颁发机构契约。</param>
    /// <param name="systemProxy">系统代理契约。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="recorder">明文落库器（可选；提供时每次启动开启代理会话、停止时收尾并在状态中给出摘要）。</param>
    /// <param name="pump">Exchange 批提交适配器（可选；停止时先刷出缓冲中的事务，使收尾摘要包含最后一批）。</param>
    public ProxyService(
        IProxyServer server,
        ICertificateAuthority certificates,
        ISystemProxy systemProxy,
        ILogSink? log = null,
        IClock? clock = null,
        ProxySessionRecorder? recorder = null,
        ExchangeBatchPump? pump = null)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(certificates);
        ArgumentNullException.ThrowIfNull(systemProxy);
        _server = server;
        _certificates = certificates;
        _systemProxy = systemProxy;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _recorder = recorder;
        _pump = pump;
    }

    /// <summary>按配置启动代理监听并返回状态快照；校验/监听失败抛出带结构化错误码的 <see cref="NetLensException"/>。</summary>
    /// <param name="options">代理配置。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<ProxyStatus> StartAsync(ProxyOptions options, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (_recorder is not null)
        {
            await _recorder.OpenSessionAsync(null, ct).ConfigureAwait(false);
        }

        try
        {
            await _server.StartAsync(options, ct).ConfigureAwait(false);
        }
        catch
        {
            // 监听失败：关闭已开启的空代理会话，避免留下悬挂会话；收尾异常不覆盖原始错误。
            await AbandonRecordingAsync().ConfigureAwait(false);
            throw;
        }

        var status = WithRecording(_server.Snapshot());
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Info,
            "NetLens.Services.Proxy.ProxyService",
            LogEvents.ProxyListenStateChanged,
            $"代理服务启动：{status.ListenAddress}:{status.Port}"));
        return status;
    }

    /// <summary>停止代理监听；若本服务启用了系统代理则尝试恢复原设置（恢复失败时保留快照并抛出错误）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task StopAsync(CancellationToken ct)
    {
        await _server.StopAsync(ct).ConfigureAwait(false);
        SystemProxySnapshot? snapshot;
        await _systemGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            snapshot = _systemSnapshot;
            if (snapshot is not null)
            {
                await _systemProxy.RestoreAsync(snapshot, ct).ConfigureAwait(false);
                _systemSnapshot = null;
            }
        }
        finally
        {
            _systemGate.Release();
        }

        if (snapshot is not null)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Info,
                "NetLens.Services.Proxy.ProxyService",
                LogEvents.ProxyListenStateChanged,
                "代理停止：系统代理设置已恢复。"));
        }

        if (_recorder is not null)
        {
            await CompleteRecordingAsync(ct).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 确保根 CA 就绪并返回证书状态：根证书尚未受信任时按其范围（用户/本机）尝试安装，
    /// 安装失败/平台不支持时把原因写入 <see cref="CertificateStatus.Warning"/>，不伪造“已信任”。
    /// </summary>
    /// <param name="machineScope"><c>true</c> 为本机范围（通常需管理员），否则为当前用户。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<CertificateStatus> EnsureCertificateAsync(bool machineScope, CancellationToken ct)
    {
        var root = await _certificates.EnsureRootAsync(ct).ConfigureAwait(false);
        var trusted = _certificates.IsRootTrusted();
        string? warning = null;
        if (!trusted)
        {
            var install = await _certificates.InstallRootAsync(machineScope, ct).ConfigureAwait(false);
            if (install.Installed)
            {
                trusted = _certificates.IsRootTrusted();
                if (!trusted)
                {
                    warning = "根证书安装已返回成功，但未在系统信任库中检测到，请重启后或手动确认信任状态。";
                }
            }
            else
            {
                warning = string.IsNullOrWhiteSpace(install.Message)
                    ? "根证书尚未安装到系统信任库。"
                    : install.Message;
            }
        }

        return BuildStatus(root, trusted, warning);
    }

    /// <summary>只读根证书状态（不触发安装；供 UI/CLI 展示信任状态）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<CertificateStatus> GetCertificateStatusAsync(CancellationToken ct)
    {
        var root = await _certificates.EnsureRootAsync(ct).ConfigureAwait(false);
        return BuildStatus(root, _certificates.IsRootTrusted(), warning: null);
    }

    /// <summary>把根证书导出为 PEM 文件（供手机等设备手动信任；只含公钥证书）。</summary>
    /// <param name="path">目标文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<CertificateStatus> ExportCertificateAsync(string path, CancellationToken ct)
    {
        var root = await _certificates.EnsureRootAsync(ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(path, root.ExportCertificatePem(), ct).ConfigureAwait(false);
        return BuildStatus(root, _certificates.IsRootTrusted(), warning: null) with { ExportPath = Path.GetFullPath(path) };
    }

    /// <summary>
    /// 把当前代理监听地址写入操作系统代理设置（记录快照以便恢复/退出还原）。
    /// 代理未运行时返回 <see cref="ErrorKind.Validation"/>；系统代理未实现时由 <see cref="ISystemProxy"/> 返回 <see cref="ErrorKind.Unsupported"/>。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public async Task EnableSystemProxyAsync(CancellationToken ct)
    {
        await _systemGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_systemSnapshot is not null)
            {
                return;
            }

            var status = _server.Snapshot();
            if (!status.Running || status.Port <= 0)
            {
                throw new NetLensException(new ErrorInfo(
                    ErrorKind.Validation,
                    "proxy.not_running",
                    "代理未运行，无法启用系统代理。",
                    "请先调用 StartAsync 启动代理监听。"));
            }

            var options = _server.Options;
            var bypass = options.BypassHosts
                .Where(static host => !string.IsNullOrWhiteSpace(host))
                .Select(static host => host.Trim())
                .ToArray();
            var settings = new SystemProxySettings(
                NormalizeProxyHost(status.ListenAddress),
                status.Port,
                bypass.Length == 0 ? null : string.Join(';', bypass),
                options.EnableLoopbackBypass);
            var snapshot = await _systemProxy.EnableAsync(settings, ct).ConfigureAwait(false);
            _systemSnapshot = snapshot;
        }
        finally
        {
            _systemGate.Release();
        }
    }

    /// <summary>按启用时记录的快照恢复系统代理设置；未启用过时为空操作。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RestoreSystemProxyAsync(CancellationToken ct)
    {
        await _systemGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_systemSnapshot is null)
            {
                return;
            }

            await _systemProxy.RestoreAsync(_systemSnapshot, ct).ConfigureAwait(false);
            _systemSnapshot = null;
        }
        finally
        {
            _systemGate.Release();
        }
    }

    /// <summary>返回代理服务器当前状态快照（线程安全）；已接入记录器时附带最近一次收尾的落库摘要。</summary>
    public Task<ProxyStatus> GetStatusAsync() => Task.FromResult(WithRecording(_server.Snapshot()));

    /// <inheritdoc />
    public void Dispose() => _systemGate.Dispose();

    private ProxyStatus WithRecording(ProxyStatus status) =>
        _recorder?.Summary is { } summary ? status with { Recording = summary } : status;

    private async Task AbandonRecordingAsync()
    {
        if (_recorder is null)
        {
            return;
        }

        try
        {
            await _recorder.CompleteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Warn,
                "NetLens.Services.Proxy.ProxyService",
                LogEvents.StorageWriteFailed,
                $"代理记录会话收尾失败：{ex.Message}",
                ex));
        }
    }

    private async Task CompleteRecordingAsync(CancellationToken ct)
    {
        if (_recorder is null)
        {
            return;
        }

        try
        {
            // 代理已停止：先刷出 Exchange 批缓冲，再用 None 收尾，避免调用方取消导致已录制的明文会话悬挂。
            if (_pump is not null)
            {
                await _pump.FlushAsync(CancellationToken.None).ConfigureAwait(false);
            }

            await _recorder.CompleteAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Warn,
                "NetLens.Services.Proxy.ProxyService",
                LogEvents.StorageWriteFailed,
                $"代理明文落库收尾失败：{ex.Message}",
                ex));
        }
    }

    private static string NormalizeProxyHost(string listenAddress)
    {
        var address = string.IsNullOrWhiteSpace(listenAddress) ? "127.0.0.1" : listenAddress.Trim();
        if (address is "0.0.0.0" or "::" or "[::]")
        {
            return "127.0.0.1";
        }

        return address;
    }

    private static CertificateStatus BuildStatus(X509Certificate2 root, bool trusted, string? warning) => new(
        RootExists: true,
        Trusted: trusted,
        Subject: root.Subject,
        Thumbprint: root.Thumbprint,
        NotBefore: ToUtcOffset(root.NotBefore),
        NotAfter: ToUtcOffset(root.NotAfter),
        ExportPath: null,
        Warning: warning);

    private static DateTimeOffset ToUtcOffset(DateTime value)
    {
        var utc = value.Kind == DateTimeKind.Utc ? value : value.ToUniversalTime();
        return new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc), TimeSpan.Zero);
    }
}

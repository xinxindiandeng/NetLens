namespace NetLens.Application.UseCases;

using System.Diagnostics;
using System.Globalization;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Applications;
using NetLens.Services.Capture;
using NetLens.Services.Proxy;
using NetLens.Services.Session;

/// <summary>用例：启动一次实时抓包（网卡或指定应用 → 会话库 → 可选导出 pcapng），供 CLI <c>capture</c> 调用。</summary>
public sealed class StartCaptureUseCase
{
    private const int MinSnapLen = 68;
    private const int MaxSnapLen = 262144;
    private const int LiveBufferSizeMB = 16;

    private readonly CaptureService _capture;
    private readonly SessionService _sessions;
    private readonly NetworkInterfaceService _interfaces;
    private readonly UseCaseRunner _runner;
    private readonly ApplicationCatalogService? _applications;
    private readonly ProxyService? _proxy;
    private readonly AppCaptureService? _appCapture;

    /// <summary>构造用例。</summary>
    /// <param name="capture">抓包服务。</param>
    /// <param name="sessions">会话服务。</param>
    /// <param name="interfaces">网络接口服务。</param>
    /// <param name="runner">用例执行器。</param>
    /// <param name="applications">应用目录服务（按应用抓包时必填；<c>null</c> 表示宿主未提供，仅网卡抓包可用）。</param>
    /// <param name="proxy">代理服务（随抓包启动代理时必填；<c>null</c> 表示宿主未提供，请求代理会返回结构化 <see cref="ErrorKind.Unsupported"/>）。</param>
    /// <param name="appCapture">应用抓包编排服务（提供时按应用抓包经其 <see cref="AppCaptureService.BuildScope"/> 解析选择与排除项；<c>null</c> 回退到应用目录选择器解析）。</param>
    public StartCaptureUseCase(
        CaptureService capture,
        SessionService sessions,
        NetworkInterfaceService interfaces,
        UseCaseRunner runner,
        ApplicationCatalogService? applications = null,
        ProxyService? proxy = null,
        AppCaptureService? appCapture = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(sessions);
        ArgumentNullException.ThrowIfNull(interfaces);
        ArgumentNullException.ThrowIfNull(runner);
        _capture = capture;
        _sessions = sessions;
        _interfaces = interfaces;
        _runner = runner;
        _applications = applications;
        _proxy = proxy;
        _appCapture = appCapture;
    }

    /// <summary>执行实时抓包；<paramref name="onPacket"/> 为逐包观察者（可空，供控制台实时显示）。</summary>
    public Task<Result<CaptureResultDto>> ExecuteAsync(
        StartCaptureRequestDto request,
        Action<PacketRecord>? onPacket,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        return _runner.RunAsync(
            "start-capture",
            async token =>
            {
                if (request.SnapLen is < MinSnapLen or > MaxSnapLen)
                {
                    return Result<CaptureResultDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_snaplen",
                        $"快照长度必须在 {MinSnapLen}–{MaxSnapLen} 字节之间：{request.SnapLen}。"));
                }

                if (request.Duration is { } duration && duration <= TimeSpan.Zero)
                {
                    return Result<CaptureResultDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_duration",
                        "抓包时长必须大于 0 秒。"));
                }

                if (request.MaxPackets is <= 0)
                {
                    return Result<CaptureResultDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_max_packets",
                        "抓包包数上限必须为正整数。"));
                }

                // 网卡解析：单网卡走原链路；多网卡（--iface 重复）逐项解析、按设备 ID 去重后走多源归并（F199 启动入口）。
                IReadOnlyList<string?> selectors = request.Interfaces is { Count: > 0 } requested ? [.. requested] : [request.Interface];
                var globalBpf = string.IsNullOrWhiteSpace(request.BpfFilter) ? null : request.BpfFilter.Trim();

                // 逐网卡 BPF（F199 逐卡参数）：与选择器顺序一一配对；数量不符直接拒绝，避免把过滤表达式静默错配到别的网卡。
                if (request.BpfFilters is { Count: > 0 } perCardFilters && perCardFilters.Count != selectors.Count)
                {
                    return Result<CaptureResultDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.invalid_interface_filters",
                        $"逐网卡过滤表达式数量（{perCardFilters.Count}）必须与网卡选择器数量（{selectors.Count}）一致。"));
                }

                var nics = new List<NetworkInterfaceInfo>();
                var nicFilters = new List<string?>();
                for (var index = 0; index < selectors.Count; index++)
                {
                    var resolved = _interfaces.Resolve(selectors[index]);
                    if (!resolved.IsSuccess)
                    {
                        return Result<CaptureResultDto>.Failure(resolved.Error!);
                    }

                    if (nics.All(item => !string.Equals(item.Id, resolved.Value!.Id, StringComparison.Ordinal)))
                    {
                        nics.Add(resolved.Value!);
                        var perCard = request.BpfFilters is { Count: > 0 } filters ? filters[index] : null;
                        nicFilters.Add(string.IsNullOrWhiteSpace(perCard) ? globalBpf : perCard.Trim());
                    }
                }

                var nic = nics[0];
                var interfaceLabel = nics.Count > 1 ? string.Join(", ", nics.Select(item => item.Name)) : nic.Name;

                // 应用选择：把 --app / --exclude-app 解析为不可变范围（固定实例 / 应用身份 / 子进程树 / 排除项）；失败时不打开抓包源。
                // v3.56：启动前多选的应用选择器会下发 AppIds（身份目标，含未来实例）与 ExcludeAppIds，与选择器形式合并为一套范围。
                AppCaptureScope? appScope = null;
                var hasAppTargets = request.Apps is { Count: > 0 } || request.AppIds is { Count: > 0 };
                var hasExcludes = request.ExcludeApps is { Count: > 0 } || request.ExcludeAppIds is { Count: > 0 };
                if (hasAppTargets)
                {
                    if (_appCapture is not null)
                    {
                        var scope = _appCapture.BuildScope(new AppCaptureSelection(
                            Selectors: request.Apps,
                            AppIds: request.AppIds,
                            ExcludeSelectors: request.ExcludeApps,
                            ExcludeAppIds: request.ExcludeAppIds,
                            IncludeChildren: request.IncludeChildren));
                        if (!scope.IsSuccess)
                        {
                            return Result<CaptureResultDto>.Failure(scope.Error!);
                        }

                        appScope = scope.Value!;
                    }
                    else
                    {
                        if (hasExcludes)
                        {
                            return Result<CaptureResultDto>.Failure(new ErrorInfo(
                                ErrorKind.Unsupported,
                                "capture.app.exclude_unavailable",
                                "当前宿主未配置应用抓包服务，无法使用排除应用。"));
                        }

                        if (request.AppIds is { Count: > 0 })
                        {
                            return Result<CaptureResultDto>.Failure(new ErrorInfo(
                                ErrorKind.Unsupported,
                                "capture.app.identity_selection_unavailable",
                                "当前宿主未配置应用抓包服务，无法按应用身份（AppId）选择。",
                                Hint: "请使用完整 CLI 或桌面组合根启动，或改用 --app 选择器。"));
                        }

                        if (_applications is null)
                        {
                            return Result<CaptureResultDto>.Failure(new ErrorInfo(
                                ErrorKind.Unsupported,
                                "capture.app.unavailable",
                                "当前宿主未配置应用目录服务，无法按应用抓包。"));
                        }

                        var scope = _applications.ResolveScope(request.Apps, request.IncludeChildren);
                        if (!scope.IsSuccess)
                        {
                            return Result<CaptureResultDto>.Failure(scope.Error!);
                        }

                        appScope = scope.Value!;
                    }
                }
                else if (hasExcludes)
                {
                    return Result<CaptureResultDto>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.capture.exclude_requires_app",
                        "排除应用需与按应用抓包一起使用（--app）。"));
                }

                // 应用定向抓包的报文常常走在环回接口上：目标进程经本机代理（如 127.0.0.1:7890）转发时，
                // 网卡上只有代理进程的流量（归属不属于目标），目标的真实报文只出现在环回接口，
                // 结果是“选好进程却抓到 0 包”。应用模式自动追加环回接口同采（已选环回时不重复）。
                // ponytail: 只补环回，不做代理链归属推断；网卡上代理进程的报文仍按范围丢弃。
                if (appScope is not null && nics.All(item => !item.IsLoopback))
                {
                    var loopback = _interfaces.List().Interfaces.FirstOrDefault(item => item.IsLoopback);
                    if (loopback is not null)
                    {
                        nics.Add(loopback);
                        nicFilters.Add(null);
                    }
                }

                var mode = appScope is null ? CaptureMode.Interface : CaptureMode.Application;
                var sessionName = string.IsNullOrWhiteSpace(request.SessionName)
                    ? $"live-{nic.Name}-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}"
                    : request.SessionName.Trim();

                if (request.Proxy is not null && _proxy is null)
                {
                    return Result<CaptureResultDto>.Failure(new ErrorInfo(
                        ErrorKind.Unsupported,
                        "app.capture.proxy_unavailable",
                        "当前宿主未配置代理服务，无法随抓包启动代理。",
                        "请使用含代理模块的桌面端或 CLI 组合根。"));
                }

                ProxyStatus? proxyStatus = null;
                try
                {
                    if (request.Proxy is { } proxyOptions)
                    {
                        proxyStatus = await _proxy!.StartAsync(ToProxyOptions(proxyOptions), token).ConfigureAwait(false);
                        if (request.EnableSystemProxy)
                        {
                            await _proxy.EnableSystemProxyAsync(token).ConfigureAwait(false);
                        }
                    }

                    // 逐网卡打开参数（F199 逐卡参数）：全局抓包参数 + 逐卡 BPF；单卡取首项，多卡整表交给多源入口。
                    var perNicOptions = new CaptureOpenOptions[nics.Count];
                    for (var index = 0; index < nics.Count; index++)
                    {
                        perNicOptions[index] = new CaptureOpenOptions(
                            Interfaces: [new InterfaceSelector(nics[index].Id, nics[index].Name)],
                            BpfFilter: nicFilters[index],
                            SnapLen: request.SnapLen,
                            Promiscuous: request.Promiscuous,
                            BufferSizeMB: LiveBufferSizeMB,
                            ImmediateMode: true,
                            CaptureLoopback: nics.Any(item => item.IsLoopback),
                            ReadTimeout: TimeSpan.FromMilliseconds(100),
                            FilePath: null,
                            Duration: request.Duration,
                            MaxPackets: request.MaxPackets);
                    }

                    var plan = new CaptureSessionPlan(
                        mode,
                        CaptureSourceKind.Pcap,
                        perNicOptions[0],
                        sessionName,
                        SourceFile: null,
                        BatchMax: 256,
                        FlushInterval: TimeSpan.FromMilliseconds(200),
                        AppScope: appScope);

                    var stopwatch = Stopwatch.StartNew();
                    var handle = nics.Count > 1
                        ? await _capture.StartMultiInterfaceAsync(
                            plan,
                            [.. nics.Select(item => new InterfaceSelector(item.Id, item.Name))],
                            watermark: null,
                            token,
                            onPacket,
                            perSourceOptions: perNicOptions).ConfigureAwait(false)
                        : await _capture.StartAsync(plan, token, onPacket).ConfigureAwait(false);
                    stopwatch.Stop();

                    var info = await _sessions.GetAsync(handle.SessionId, CancellationToken.None).ConfigureAwait(false);

                    string? outputPath = null;
                    long exportedBytes = 0;
                    if (!string.IsNullOrWhiteSpace(request.OutputFile))
                    {
                        outputPath = Path.GetFullPath(request.OutputFile);
                        await _sessions.ExportPcapngAsync(handle.SessionId, outputPath, CancellationToken.None).ConfigureAwait(false);
                        exportedBytes = File.Exists(outputPath) ? new FileInfo(outputPath).Length : 0;
                    }

                    // 正常路径先停止代理并回填明文落库摘要；置空后 finally 不再重复停止。
                    var finalProxy = proxyStatus is null ? null : await StopProxyAsync(proxyStatus).ConfigureAwait(false);
                    proxyStatus = null;
                    return Result<CaptureResultDto>.Success(new CaptureResultDto(
                        handle.SessionId,
                        handle.Name,
                        handle.Mode,
                        handle.SourceKind,
                        interfaceLabel,
                        info?.PacketCount ?? 0,
                        info?.ByteCount ?? 0,
                        stopwatch.Elapsed.TotalSeconds,
                        outputPath,
                        exportedBytes,
                        finalProxy is null ? null : ToProxyDto(finalProxy)));
                }
                finally
                {
                    if (proxyStatus is not null)
                    {
                        await StopProxyAsync(proxyStatus).ConfigureAwait(false);
                    }
                }
            },
            ct);
    }

    private static ProxyOptions ToProxyOptions(ProxyOptionsDto dto) => new()
    {
        ListenAddress = string.IsNullOrWhiteSpace(dto.ListenAddress) ? "127.0.0.1" : dto.ListenAddress.Trim(),
        Port = dto.Port,
        EnableHttpsInterception = dto.EnableHttpsInterception,
        BypassHosts = dto.BypassHosts ?? [],
        Socks5Username = dto.Socks5Username,
        Socks5Password = dto.Socks5Password,
        UpstreamProxy = dto.UpstreamProxy,
    };

    private static ProxyStatusDto ToProxyDto(ProxyStatus status) => new(
        status.ListenAddress,
        status.Port,
        status.Running,
        status.Warning,
        status.Recording is { SessionId: > 0 } recording
            ? new ProxyRecordingDto(
                recording.SessionId,
                recording.Connections,
                recording.DecryptedConnections,
                recording.Packets,
                recording.Bytes,
                recording.Exchanges,
                recording.Http2Connections,
                recording.Http2Exchanges,
                recording.WebSocketMessages)
            : null);

    /// <summary>停止随抓包启动的代理并回填明文落库摘要；停止异常只影响代理，不覆盖抓包结果。</summary>
    private async Task<ProxyStatus> StopProxyAsync(ProxyStatus started)
    {
        try
        {
            // 停止代理内部先恢复系统代理再关监听；收尾失败只影响代理，不覆盖已完成的抓包结果。
            await _proxy!.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // ponytail: 收尾异常（如系统代理还原被拒）由 ProxyService 写日志，此处不覆盖抓包结果。
        }

        var finalStatus = await _proxy!.GetStatusAsync().ConfigureAwait(false);
        return started with { Recording = finalStatus.Recording ?? started.Recording };
    }
}

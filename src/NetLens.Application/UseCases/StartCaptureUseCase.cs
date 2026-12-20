namespace NetLens.Application.UseCases;

using System.Diagnostics;
using System.Globalization;
using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Applications;
using NetLens.Services.Capture;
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

    /// <summary>构造用例。</summary>
    /// <param name="capture">抓包服务。</param>
    /// <param name="sessions">会话服务。</param>
    /// <param name="interfaces">网络接口服务。</param>
    /// <param name="runner">用例执行器。</param>
    /// <param name="applications">应用目录服务（按应用抓包时必填；<c>null</c> 表示宿主未提供，仅网卡抓包可用）。</param>
    public StartCaptureUseCase(
        CaptureService capture,
        SessionService sessions,
        NetworkInterfaceService interfaces,
        UseCaseRunner runner,
        ApplicationCatalogService? applications = null)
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

                var resolved = _interfaces.Resolve(request.Interface);
                if (!resolved.IsSuccess)
                {
                    return Result<CaptureResultDto>.Failure(resolved.Error!);
                }

                var nic = resolved.Value!;

                // 应用选择：把 --app 选择器解析为不可变范围（固定实例 / 应用身份 / 子进程树）；失败时不打开抓包源。
                AppCaptureScope? appScope = null;
                if (request.Apps is { Count: > 0 })
                {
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

                var mode = appScope is null ? CaptureMode.Interface : CaptureMode.Application;
                var bpf = string.IsNullOrWhiteSpace(request.BpfFilter) ? null : request.BpfFilter.Trim();
                var sessionName = string.IsNullOrWhiteSpace(request.SessionName)
                    ? $"live-{nic.Name}-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}"
                    : request.SessionName.Trim();

                var options = new CaptureOpenOptions(
                    Interfaces: [new InterfaceSelector(nic.Id, nic.Name)],
                    BpfFilter: bpf,
                    SnapLen: request.SnapLen,
                    Promiscuous: request.Promiscuous,
                    BufferSizeMB: LiveBufferSizeMB,
                    ImmediateMode: true,
                    CaptureLoopback: nic.IsLoopback,
                    ReadTimeout: TimeSpan.FromMilliseconds(100),
                    FilePath: null,
                    Duration: request.Duration,
                    MaxPackets: request.MaxPackets);
                var plan = new CaptureSessionPlan(
                    mode,
                    CaptureSourceKind.Pcap,
                    options,
                    sessionName,
                    SourceFile: null,
                    BatchMax: 256,
                    FlushInterval: TimeSpan.FromMilliseconds(200),
                    AppScope: appScope);

                var stopwatch = Stopwatch.StartNew();
                var handle = await _capture.StartAsync(plan, token, onPacket).ConfigureAwait(false);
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

                return Result<CaptureResultDto>.Success(new CaptureResultDto(
                    handle.SessionId,
                    handle.Name,
                    handle.Mode,
                    handle.SourceKind,
                    nic.Name,
                    info?.PacketCount ?? 0,
                    info?.ByteCount ?? 0,
                    stopwatch.Elapsed.TotalSeconds,
                    outputPath,
                    exportedBytes));
            },
            ct);
    }
}

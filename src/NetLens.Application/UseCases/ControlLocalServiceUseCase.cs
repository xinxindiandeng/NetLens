namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Application.Dto;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.LocalServices;
using NetLens.Services.Proxy;

/// <summary>本地服务启停命令。</summary>
/// <param name="Service">服务名：<c>api</c> / <c>mcp</c> / <c>proxy</c>（不区分大小写）。</param>
/// <param name="Start"><c>true</c> 启动，<c>false</c> 停止。</param>
/// <param name="Port">端口（可空 = 服务默认端口；0 表示系统自动分配，仅 API / MCP）。</param>
/// <param name="LoopbackOnly">API 是否只监听回环（默认 true；false 需调用方已取得用户确认）。</param>
public sealed record ControlLocalServiceCommand(string Service, bool Start, int? Port = null, bool LoopbackOnly = true);

/// <summary>
/// 用例：本地服务启停与状态（§6.1 / UI 规范 §26.6 <c>ControlLocalServiceUseCase</c>）：
/// 统一编排本地 API（<see cref="LocalApiService"/>）、MCP（<see cref="McpServerService"/>）与代理（<see cref="ProxyService"/>）；
/// 端口非法 / 已运行由服务抛出中文原因，经执行器归一为失败结果。
/// </summary>
public sealed class ControlLocalServiceUseCase
{
    /// <summary>本地 API 服务名。</summary>
    public const string ApiService = "api";

    /// <summary>MCP 服务名。</summary>
    public const string McpService = "mcp";

    /// <summary>代理服务名。</summary>
    public const string ProxyName = "proxy";

    private const int DefaultProxyPort = 8888;
    private readonly LocalApiService _api;
    private readonly McpServerService _mcp;
    private readonly ProxyService _proxy;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例。</summary>
    /// <param name="api">本地 API 服务。</param>
    /// <param name="mcp">MCP 服务。</param>
    /// <param name="proxy">代理服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ControlLocalServiceUseCase(
        LocalApiService api,
        McpServerService mcp,
        ProxyService proxy,
        UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(api);
        ArgumentNullException.ThrowIfNull(mcp);
        ArgumentNullException.ThrowIfNull(proxy);
        ArgumentNullException.ThrowIfNull(runner);
        _api = api;
        _mcp = mcp;
        _proxy = proxy;
        _runner = runner;
    }

    /// <summary>启动或停止指定本地服务。</summary>
    /// <param name="command">控制命令。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<LocalServiceStatusDto>> ExecuteAsync(ControlLocalServiceCommand command, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(command);
        return _runner.RunAsync(
            "control-local-service",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var service = Normalize(command.Service);
                return service switch
                {
                    ApiService => Result<LocalServiceStatusDto>.Success(ControlApi(command)),
                    McpService => Result<LocalServiceStatusDto>.Success(ControlMcp(command)),
                    _ => Result<LocalServiceStatusDto>.Success(await ControlProxyAsync(command, token).ConfigureAwait(false)),
                };
            },
            ct);
    }

    /// <summary>查询本地服务当前状态。</summary>
    /// <param name="service">服务名：<c>api</c> / <c>mcp</c> / <c>proxy</c>。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<LocalServiceStatusDto>> GetStatusAsync(string service, CancellationToken ct)
    {
        return _runner.RunAsync(
            "query-local-service-status",
            async token =>
            {
                token.ThrowIfCancellationRequested();
                var normalized = Normalize(service);
                return normalized switch
                {
                    ApiService => Result<LocalServiceStatusDto>.Success(ApiStatus()),
                    McpService => Result<LocalServiceStatusDto>.Success(McpStatus()),
                    _ => Result<LocalServiceStatusDto>.Success(await ProxyStatusAsync(token).ConfigureAwait(false)),
                };
            },
            ct);
    }

    private LocalServiceStatusDto ControlApi(ControlLocalServiceCommand command)
    {
        if (command.Start)
        {
            var actual = _api.Start(command.Port ?? LocalApiService.DefaultPort, command.LoopbackOnly);
            return new LocalServiceStatusDto(ApiService, true, actual, _api.LoopbackOnly ? "仅监听本机回环地址" : "监听所有网卡（需确认）");
        }

        _api.Stop();
        return new LocalServiceStatusDto(ApiService, false, _api.Port, "已停止");
    }

    private LocalServiceStatusDto ControlMcp(ControlLocalServiceCommand command)
    {
        if (command.Start)
        {
            var actual = _mcp.Start(command.Port ?? McpServerService.DefaultPort);
            return new LocalServiceStatusDto(McpService, true, actual, _mcp.ConnectionUrl);
        }

        _mcp.Stop();
        return new LocalServiceStatusDto(McpService, false, _mcp.Port, "已停止");
    }

    private async Task<LocalServiceStatusDto> ControlProxyAsync(ControlLocalServiceCommand command, CancellationToken ct)
    {
        if (command.Start)
        {
            var port = command.Port ?? DefaultProxyPort;
            if (port is < 1 or > 65535)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.local_service.invalid_port", $"代理端口非法：{port}（应在 1–65535）。"));
            }

            var status = await _proxy.StartAsync(new ProxyOptions { Port = port }, ct).ConfigureAwait(false);
            return new LocalServiceStatusDto(ProxyName, status.Running, status.Port, status.Warning ?? status.State.ToString());
        }

        await _proxy.StopAsync(ct).ConfigureAwait(false);
        return new LocalServiceStatusDto(ProxyName, false, command.Port ?? DefaultProxyPort, "已停止");
    }

    private LocalServiceStatusDto ApiStatus()
    {
        var detail = _api.IsRunning ? (_api.HasToken ? "运行中（已启用 Token）" : "运行中（未启用 Token）") : "未启动";
        return new LocalServiceStatusDto(ApiService, _api.IsRunning, _api.Port, detail);
    }

    private LocalServiceStatusDto McpStatus() =>
        new(McpService, _mcp.IsRunning, _mcp.Port, _mcp.IsRunning ? _mcp.ConnectionUrl : "未启动");

    private async Task<LocalServiceStatusDto> ProxyStatusAsync(CancellationToken ct)
    {
        var status = await _proxy.GetStatusAsync().ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
        return new LocalServiceStatusDto(ProxyName, status.Running, status.Port, status.Warning ?? status.State.ToString());
    }

    private static string Normalize(string? service)
    {
        var normalized = (service ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            ApiService => ApiService,
            McpService => McpService,
            ProxyName => ProxyName,
            _ => throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "app.local_service.unknown", $"未知的本地服务：{service}（可用 api / mcp / proxy）。")),
        };
    }
}

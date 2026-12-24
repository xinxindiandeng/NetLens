namespace NetLens.UI;

using System.Globalization;
using System.Text;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Services.Diagnostics;

/// <summary>
/// 归属诊断视图模型（§5 诊断/设置 <c>AttributionDiagnosticsViewModel</c>）：
/// 只读展示平台/抓包路径、组件可用性（Npcap / ETW / WinDivert / 系统连接表 / 应用目录）、Flow 过滤模式、
/// 流归属表大小与快照、未归属率、范围外/未解析丢弃、ETW 兜底与可操作建议；不展示包载荷。
/// 抓包生命周期事件只用于跟踪当前/最近会话 ID 并提示刷新，不自动扫描会话数据（刷新由页面进入或手动触发）。
/// </summary>
public sealed class AttributionDiagnosticsViewModel : ObservableObject
{
    /// <summary>流归属表快照（TopFlows）默认条数。</summary>
    public const int DefaultTopFlows = 20;

    /// <summary>快照条数上限（与服务层截断一致）。</summary>
    internal const int MaxTopFlows = 200;

    private readonly GetAttributionDiagnosticsUseCase? _useCase;
    private readonly DiagnosticsService? _diagnosticsService;
    private Func<CancellationToken, Task<string?>>? _pickExportPath;
    private Action<string>? _openComponentGuide;
    private AttributionDiagnosticsDto? _diagnostics;
    private IReadOnlyList<FlowOwnerRowDto> _topFlows = [];
    private bool _isRefreshing;
    private bool _isExporting;
    private long? _activeSessionId;
    private long? _lastSessionId;
    private string _statusText = "尚未刷新归属诊断。";

    /// <summary>构造归属诊断视图模型。</summary>
    /// <param name="useCase">归属诊断用例（可空；缺失时刷新给出可读失败提示）。</param>
    /// <param name="diagnosticsService">诊断服务（导出诊断包；可空时导出给出可读失败提示）。</param>
    /// <param name="events">应用事件总线（可空；仅用于跟踪活动/最近会话并提示刷新）。</param>
    /// <param name="topFlows">流归属表快照条数（0–200，默认 20）。</param>
    public AttributionDiagnosticsViewModel(
        GetAttributionDiagnosticsUseCase? useCase = null,
        DiagnosticsService? diagnosticsService = null,
        IAppEventBus? events = null,
        int topFlows = DefaultTopFlows)
    {
        _useCase = useCase;
        _diagnosticsService = diagnosticsService;
        TopFlowsLimit = Math.Clamp(topFlows, 0, MaxTopFlows);
        RefreshCommand = new AsyncCommand(() => RefreshAsync());
        ExportDiagnosticsCommand = new AsyncCommand(() => ExportDiagnosticsAsync());
        OpenComponentGuideCommand = new RelayCommand(OpenComponentGuide);
        if (events is not null)
        {
            events.Subscribe<CaptureScopeChanged>((change, _) => OnScopeChanged(change));
            events.Subscribe<CaptureStateChanged>((change, _) => OnCaptureStateChanged(change));
        }
    }

    /// <summary>最近一次成功读取的诊断快照（未刷新或尚未成功时为 <c>null</c>）。</summary>
    public AttributionDiagnosticsDto? Diagnostics
    {
        get => _diagnostics;
        private set
        {
            if (SetProperty(ref _diagnostics, value))
            {
                OnPropertyChanged(nameof(HasDiagnostics));
                OnPropertyChanged(nameof(ComponentGuideText));
            }
        }
    }

    /// <summary>是否存在诊断快照。</summary>
    public bool HasDiagnostics => Diagnostics is not null;

    /// <summary>流归属表快照（TopFlows；空表示无活动应用抓包或尚无归属命中）。</summary>
    public IReadOnlyList<FlowOwnerRowDto> TopFlows
    {
        get => _topFlows;
        private set
        {
            if (SetProperty(ref _topFlows, value))
            {
                OnPropertyChanged(nameof(HasTopFlows));
            }
        }
    }

    /// <summary>是否存在流归属快照行。</summary>
    public bool HasTopFlows => TopFlows.Count > 0;

    /// <summary>当前活动抓包会话 ID（抓包中；未抓包为 <c>null</c>）。</summary>
    public long? ActiveSessionId
    {
        get => _activeSessionId;
        private set
        {
            if (SetProperty(ref _activeSessionId, value))
            {
                OnPropertyChanged(nameof(QuerySessionId));
            }
        }
    }

    /// <summary>最近一次已结束的抓包会话 ID（抓包结束后保留用于查看该会话归属汇总）。</summary>
    public long? LastSessionId
    {
        get => _lastSessionId;
        private set
        {
            if (SetProperty(ref _lastSessionId, value))
            {
                OnPropertyChanged(nameof(QuerySessionId));
            }
        }
    }

    /// <summary>刷新诊断时使用的会话 ID：活动会话优先，其次最近结束的会话；都无则为 <c>null</c>（静态环境诊断）。</summary>
    public long? QuerySessionId => ActiveSessionId ?? LastSessionId;

    /// <summary>流归属表快照条数上限（构造时确定）。</summary>
    public int TopFlowsLimit { get; }

    /// <summary>是否正在刷新诊断（防重入）。</summary>
    public bool IsRefreshing
    {
        get => _isRefreshing;
        private set => SetProperty(ref _isRefreshing, value);
    }

    /// <summary>是否正在导出诊断包（防重入）。</summary>
    public bool IsExporting
    {
        get => _isExporting;
        private set => SetProperty(ref _isExporting, value);
    }

    /// <summary>最近一次操作结果（成功摘要或可读失败原因）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>
    /// 组件指南文本（当前诊断的组件状态 + 建议列表汇总）：用于“组件指南”对话框或未接入窗口时的状态提示。
    /// 未刷新诊断前返回引导文本。
    /// </summary>
    public string ComponentGuideText => Diagnostics is { } diagnostics
        ? BuildGuide(diagnostics)
        : "请先点击「刷新」获取归属诊断，再查看组件指南。";

    /// <summary>刷新归属诊断（只读；失败保留上次成功结果并写入可读状态）。</summary>
    public AsyncCommand RefreshCommand { get; }

    /// <summary>导出诊断包（经宿主注入的路径选择器选择输出文件；不包含包载荷，默认脱敏）。</summary>
    public AsyncCommand ExportDiagnosticsCommand { get; }

    /// <summary>打开组件指南（经宿主注入的展示回调；未接入时在状态文本中给出指引）。</summary>
    public RelayCommand OpenComponentGuideCommand { get; }

    /// <summary>
    /// 注入诊断包导出路径选择器（由桌面主窗口接线到文件保存对话框；返回 <c>null</c>/空白表示取消）。
    /// </summary>
    /// <param name="pickExportPath">路径选择委托；<c>null</c> 表示卸载。</param>
    public void AttachExportPathPicker(Func<CancellationToken, Task<string?>>? pickExportPath) => _pickExportPath = pickExportPath;

    /// <summary>
    /// 注入组件指南展示回调（由桌面主窗口接线到提示对话框；参数为 <see cref="ComponentGuideText"/>）。
    /// </summary>
    /// <param name="openComponentGuide">展示委托；<c>null</c> 表示卸载。</param>
    public void AttachComponentGuide(Action<string>? openComponentGuide) => _openComponentGuide = openComponentGuide;

    /// <summary>刷新归属诊断：读取当前/最近会话的组件可用性、过滤计数与流归属表；失败不清空上次成功结果。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_useCase is null)
        {
            StatusText = "失败：当前宿主未接入归属诊断用例。";
            return;
        }

        if (IsRefreshing)
        {
            StatusText = "诊断刷新中，请稍候。";
            return;
        }

        IsRefreshing = true;
        try
        {
            var result = await _useCase.ExecuteAsync(
                new GetAttributionDiagnosticsQuery(QuerySessionId, TopFlowsLimit),
                ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：读取归属诊断：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            Diagnostics = result.Value.Diagnostics;
            TopFlows = result.Value.TopFlows;
            StatusText = $"诊断已刷新：{result.Value.Diagnostics.FlowFilterMode}";
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消刷新归属诊断。";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取归属诊断异常：{ex.Message}";
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    /// <summary>
    /// 导出诊断包（JSON，先写临时文件再原子替换；默认脱敏不导出载荷）：
    /// 需宿主接入 <see cref="DiagnosticsService"/> 与路径选择器；取消不写文件并给出可读提示。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public async Task ExportDiagnosticsAsync(CancellationToken ct = default)
    {
        if (_diagnosticsService is null)
        {
            StatusText = "失败：当前宿主未接入诊断服务。";
            return;
        }

        if (IsExporting)
        {
            StatusText = "诊断包导出中，请稍候。";
            return;
        }

        if (_pickExportPath is null)
        {
            StatusText = "失败：当前宿主未接入诊断导出路径选择器。";
            return;
        }

        string? path;
        try
        {
            path = await _pickExportPath(ct).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消导出诊断包。";
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：选择导出路径异常：{ex.Message}";
            return;
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            StatusText = "已取消导出诊断包。";
            return;
        }

        IsExporting = true;
        try
        {
            var result = await _diagnosticsService.ExportDiagnosticsAsync(ExportOptions(), path!, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：导出诊断包：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            var bundle = result.Value;
            StatusText = string.Create(
                CultureInfo.InvariantCulture,
                $"诊断包已导出：{bundle.Path}（{bundle.Bytes} 字节，日志 {bundle.LogCount} 条，故障 {bundle.FaultCount} 条）");
        }
        catch (OperationCanceledException)
        {
            StatusText = "已取消导出诊断包。";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：导出诊断包异常：{ex.Message}";
        }
        finally
        {
            IsExporting = false;
        }
    }

    /// <summary>打开组件指南：调用宿主注入的展示回调；未接入时在状态文本中给出指引。</summary>
    public void OpenComponentGuide()
    {
        var text = ComponentGuideText;
        if (_openComponentGuide is null)
        {
            StatusText = $"失败：当前宿主未接入组件指南窗口。{text}";
            return;
        }

        try
        {
            _openComponentGuide(text);
            StatusText = "已打开归属组件指南。";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：打开组件指南异常：{ex.Message}";
        }
    }

    /// <summary>诊断包导出选项：日志 / 故障 / 环境（模块健康）全含，默认脱敏、不含会话载荷。</summary>
    private static DiagnosticsExportOptions ExportOptions() => new(
        IncludeLogs: true,
        IncludeFaults: true,
        IncludeEnvironment: true,
        IncludeSessionSample: false,
        RedactPayload: true);

    private static string BuildGuide(AttributionDiagnosticsDto diagnostics)
    {
        var builder = new StringBuilder();
        builder.AppendLine("【按应用归属组件】");
        builder.AppendLine($"平台：{diagnostics.Platform}");
        builder.AppendLine($"抓包路径：{diagnostics.CapturePath}");
        builder.AppendLine($"Npcap：{(diagnostics.NpcapAvailable ? "可用" : "不可用")}");
        builder.AppendLine($"ETW 归属兜底：{(diagnostics.EtwAvailable ? "可用" : "不可用")}");
        builder.AppendLine($"WinDivert 内核归属：{(diagnostics.WinDivertAvailable ? "可用" : "未启用")}");
        builder.AppendLine($"系统连接表：{(diagnostics.ConnectionTableAvailable ? "可用" : "不可用")}");
        builder.AppendLine($"应用目录：{(diagnostics.CatalogAvailable ? "可用" : "不可用")}");
        builder.AppendLine($"Flow 过滤模式：{diagnostics.FlowFilterMode}");
        builder.AppendLine();
        builder.AppendLine("【建议】");
        if (diagnostics.Hints.Count == 0)
        {
            builder.AppendLine("当前没有额外建议。");
        }
        else
        {
            foreach (var hint in diagnostics.Hints)
            {
                if (!string.IsNullOrWhiteSpace(hint))
                {
                    builder.AppendLine("· " + hint);
                }
            }
        }

        return builder.ToString().TrimEnd();
    }

    private ValueTask OnScopeChanged(CaptureScopeChanged change)
    {
        if (ActiveSessionId is null)
        {
            ActiveSessionId = change.SessionId;
        }

        if (ActiveSessionId == change.SessionId && Diagnostics is not null)
        {
            StatusText = "抓包范围已变化：点击「刷新」查看最新诊断。";
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask OnCaptureStateChanged(CaptureStateChanged change)
    {
        if (change.Capturing)
        {
            if (ActiveSessionId != change.SessionId)
            {
                ActiveSessionId = change.SessionId;
                LastSessionId = null;
                if (Diagnostics is not null)
                {
                    StatusText = "抓包已开始：点击「刷新」查看最新诊断。";
                }
            }

            return ValueTask.CompletedTask;
        }

        if (ActiveSessionId == change.SessionId)
        {
            LastSessionId = change.SessionId;
            ActiveSessionId = null;
            StatusText = "抓包已结束：点击「刷新」查看该会话的归属汇总。";
        }

        return ValueTask.CompletedTask;
    }
}

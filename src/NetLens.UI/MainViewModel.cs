namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.UI.Services;

/// <summary>
/// 主窗口视图模型（MVP 闭环，ADR-0001）：会话列表 → 导入 HAR/pcap → 包列表（可过滤）→ 协议树详情 → 搜索 → 导出。
/// 只编排应用层用例，不直接访问存储/解析模块；所有可预期失败都转成 <see cref="StatusText"/>，不向视图抛异常。
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    private const int PacketPageSize = 200;
    private const int SearchMaxResults = 200;

    private readonly ListSessionsUseCase _listSessions;
    private readonly ImportCaptureFileUseCase _import;
    private readonly QueryPacketsUseCase _queryPackets;
    private readonly GetPacketDetailUseCase _packetDetail;
    private readonly SearchTrafficUseCase _search;
    private readonly ExportSessionUseCase _export;
    private readonly GetPacketHexUseCase _packetHex;
    private readonly ManagePacketNotesUseCase? _notes;
    private readonly IAppEventBus? _events;
    private readonly PacketPresentationService _presentation;
    private readonly ExportPayloadUseCase? _exportPayload;

    private string _importPath = string.Empty;
    private string _searchText = string.Empty;
    private string _filterExpression = string.Empty;
    private string _exportPath = string.Empty;
    private string _format = "pcapng";
    private string _detailText = "选择左侧会话并点击包列表中的一行查看协议树。";
    private string _statusText = "就绪";
    private long? _currentSessionId;
    private long? _currentPacketId;
    private SessionDto? _selectedSession;
    private readonly List<SessionDto> _allSessions = [];
    private string _sessionModeFilter = "all";

    /// <summary>会话模式筛选：<c>all</c> / <c>capture</c>（抓包产生的会话）/ <c>proxy</c>（代理会话）。</summary>
    public string SessionModeFilter
    {
        get => _sessionModeFilter;
        set
        {
            if (SetProperty(ref _sessionModeFilter, value ?? "all"))
            {
                ApplySessionModeFilter();
            }
        }
    }

    /// <summary>会话按模式的计数摘要（全部 / 抓包 / 代理），供筛选 chip 显示。</summary>
    public (int All, int Capture, int Proxy) SessionModeCounts =>
        (_allSessions.Count,
            _allSessions.Count(item => item.Mode != CaptureMode.Proxy),
            _allSessions.Count(item => item.Mode == CaptureMode.Proxy));

    /// <summary>构造主视图模型（依赖由组合根注入）。</summary>
    public MainViewModel(
        ListSessionsUseCase listSessions,
        ImportCaptureFileUseCase import,
        QueryPacketsUseCase queryPackets,
        GetPacketDetailUseCase packetDetail,
        SearchTrafficUseCase search,
        ExportSessionUseCase export,
        GetPacketHexUseCase packetHex,
        ManagePacketNotesUseCase? notes = null,
        IAppEventBus? events = null,
        PacketPresentationService? presentation = null,
        ExportPayloadUseCase? exportPayload = null)
    {
        ArgumentNullException.ThrowIfNull(listSessions);
        ArgumentNullException.ThrowIfNull(import);
        ArgumentNullException.ThrowIfNull(queryPackets);
        ArgumentNullException.ThrowIfNull(packetDetail);
        ArgumentNullException.ThrowIfNull(search);
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(packetHex);
        _listSessions = listSessions;
        _import = import;
        _queryPackets = queryPackets;
        _packetDetail = packetDetail;
        _search = search;
        _export = export;
        _packetHex = packetHex;
        _notes = notes;
        _events = events;
        _presentation = presentation ?? new PacketPresentationService();
        _exportPayload = exportPayload;

        // §24.2（11）：备注在别处增删时增量刷新（三个页面各有一个详情坞，只有可见的那个会重读）
        _events?.Subscribe<NoteChanged>((change, _) =>
        {
            NotesChanged?.Invoke(this, change);
            return ValueTask.CompletedTask;
        });
    }

    /// <summary>会话列表（文本行，Id 为会话 ID）。</summary>
    public ObservableCollection<RowItem> Sessions { get; } = [];

    /// <summary>会话列表（结构化 DTO，供工作台会话选择与会话表使用）。</summary>
    public ObservableCollection<SessionDto> SessionItems { get; } = [];

    /// <summary>当前会话包列表（文本行，Id 为包 ID）。</summary>
    public ObservableCollection<RowItem> Packets { get; } = [];

    /// <summary>当前会话包列表（结构化 DTO，供 Web / 归属诊断工作台做纯函数分析）。</summary>
    /// <remarks>F299：切 <see cref="BatchObservableCollection{T}"/>，分页查询的一整页一次性灌入只发一条通知。</remarks>
    public BatchObservableCollection<PacketRowDto> PacketRows { get; } = [];

    /// <summary>搜索结果列表（文本行，Id 为包 ID）。</summary>
    public ObservableCollection<RowItem> SearchHits { get; } = [];

    /// <summary>导出格式下拉选项。</summary>
    public IReadOnlyList<string> ExportFormats { get; } = ["pcapng", "har", "json", "csv", "curl", "md"];

    /// <summary>载荷导出格式选项（详情坞字节视图「导出包载荷」用）。</summary>
    public IReadOnlyList<string> PayloadExportFormats { get; } = ["hex", "base64", "raw", "text"];

    /// <summary>导入文件路径（pcap/pcapng/har）。</summary>
    public string ImportPath
    {
        get => _importPath;
        set => SetProperty(ref _importPath, value ?? string.Empty);
    }

    /// <summary>搜索文本。</summary>
    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value ?? string.Empty);
    }

    /// <summary>显示过滤器表达式（空表示不过滤）。</summary>
    public string FilterExpression
    {
        get => _filterExpression;
        set => SetProperty(ref _filterExpression, value ?? string.Empty);
    }

    /// <summary>导出输出路径（空则导出到临时目录）。</summary>
    public string ExportPath
    {
        get => _exportPath;
        set => SetProperty(ref _exportPath, value ?? string.Empty);
    }

    /// <summary>当前导出格式：pcapng/har/json/csv/curl/md。</summary>
    public string Format
    {
        get => _format;
        set => SetProperty(ref _format, string.IsNullOrWhiteSpace(value) ? "pcapng" : value.Trim().ToLowerInvariant());
    }

    /// <summary>协议树详情文本。</summary>
    public string DetailText
    {
        get => _detailText;
        private set => SetProperty(ref _detailText, value);
    }

    /// <summary>底部状态文本（操作结果/错误提示）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>当前选中的会话 ID（无选中为 <c>null</c>）。</summary>
    public long? CurrentSessionId
    {
        get => _currentSessionId;
        private set
        {
            if (SetProperty(ref _currentSessionId, value))
            {
                OnPropertyChanged(nameof(SelectedSession));
            }
        }
    }

    /// <summary>当前选中的会话（DTO；未选中或列表已刷新掉时为 <c>null</c>）。</summary>
    public SessionDto? SelectedSession
    {
        get
        {
            if (CurrentSessionId is not { } id)
            {
                return null;
            }

            return _selectedSession is { } cached && cached.Id == id
                ? cached
                : SessionItems.FirstOrDefault(item => item.Id == id);
        }
    }

    /// <summary>当前选中的包 ID（无选中为 <c>null</c>）。</summary>
    public long? CurrentPacketId
    {
        get => _currentPacketId;
        private set => SetProperty(ref _currentPacketId, value);
    }

    /// <summary>
    /// 最近一次 <see cref="InspectPacketAsync"/> 读到的包详情（读取失败时保持上一次成功值）。
    /// 会话管理页搜索结果不在当前 200 行页内时，用它在详情坞填充标题/标签/长度等头部字段。
    /// </summary>
    public PacketDetailDto? LastInspectedDetail { get; private set; }

    /// <summary>刷新会话列表（不清空当前会话选择；若会话已消失则重置当前会话）。</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        try
        {
            var result = await _listSessions.ExecuteAsync(ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                StatusText = Failure("列出会话", result.Error);
                return;
            }

            var sessions = result.Value ?? [];
            _allSessions.Clear();
            _allSessions.AddRange(sessions);
            ApplySessionModeFilter();

            _selectedSession = CurrentSessionId is { } selectedId ? sessions.FirstOrDefault(item => item.Id == selectedId) : null;
            if (CurrentSessionId is { } current && _allSessions.All(item => item.Id != current))
            {
                CurrentSessionId = null;
                Packets.Clear();
                PacketRows.Clear();
                PacketRows.Flush();
                SearchHits.Clear();
                DetailText = "选择左侧会话并点击包列表中的一行查看协议树。";
            }

            OnPropertyChanged(nameof(SelectedSession));

            StatusText = $"共 {SessionItems.Count} 个会话";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：刷新会话列表异常：{ex.Message}";
        }
    }

    /// <summary>按当前模式筛选重建会话列表（只影响显示，不动底层数据）。</summary>
    private void ApplySessionModeFilter()
    {
        Sessions.Clear();
        SessionItems.Clear();
        foreach (var session in _allSessions)
        {
            var matched = _sessionModeFilter switch
            {
                "proxy" => session.Mode == CaptureMode.Proxy,
                "capture" => session.Mode != CaptureMode.Proxy,
                _ => true,
            };
            if (!matched)
            {
                continue;
            }

            Sessions.Add(new RowItem(session.Id, FormatSession(session)));
            SessionItems.Add(session);
        }

        OnPropertyChanged(nameof(SessionModeCounts));
    }

    /// <summary>选中会话并加载第一页包（使用当前过滤表达式）。</summary>
    public async Task OpenSessionAsync(long sessionId, CancellationToken ct = default)
    {
        CurrentSessionId = sessionId;
        _selectedSession = SessionItems.FirstOrDefault(item => item.Id == sessionId);
        OnPropertyChanged(nameof(SelectedSession));
        CurrentPacketId = null;
        SearchHits.Clear();
        await LoadPacketsAsync(sessionId, FilterExpression, ct).ConfigureAwait(true);
    }

    /// <summary>重新应用过滤表达式查询当前会话的包。</summary>
    public async Task ApplyFilterAsync(CancellationToken ct = default)
    {
        if (CurrentSessionId is not { } sessionId)
        {
            StatusText = "失败：请先选择会话。";
            return;
        }

        await LoadPacketsAsync(sessionId, FilterExpression, ct).ConfigureAwait(true);
    }

    /// <summary>导入 <see cref="ImportPath"/> 指向的抓包文件并自动选中新会话。</summary>
    public async Task ImportAsync(CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(ImportPath))
        {
            StatusText = "失败：请输入要导入的文件路径。";
            return;
        }

        try
        {
            var result = await _import.ExecuteAsync(ImportPath.Trim(), null, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("导入", result.Error);
                return;
            }

            var imported = result.Value;
            await RefreshAsync(ct).ConfigureAwait(true);
            CurrentSessionId = imported.SessionId;
            await OpenSessionAsync(imported.SessionId, ct).ConfigureAwait(true);
            StatusText = $"导入成功：会话 {imported.SessionId}「{imported.Name}」{imported.PacketCount} 包 / {imported.ByteCount} 字节；{StatusText}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：导入异常：{ex.Message}";
        }
    }

    /// <summary>在当前会话内搜索（附带当前过滤表达式作为预过滤）。</summary>
    public async Task SearchAsync(CancellationToken ct = default)
    {
        if (CurrentSessionId is not { } sessionId)
        {
            StatusText = "失败：请先选择会话。";
            return;
        }

        if (string.IsNullOrWhiteSpace(SearchText))
        {
            StatusText = "失败：请输入搜索关键字。";
            return;
        }

        try
        {
            var command = new SearchTrafficCommand(
                sessionId,
                SearchText,
                Filter: string.IsNullOrWhiteSpace(FilterExpression) ? null : FilterExpression,
                MaxResults: SearchMaxResults);
            var result = await _search.ExecuteAsync(command, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("搜索", result.Error);
                return;
            }

            var search = result.Value;
            SearchHits.Clear();
            foreach (var hit in search.Hits)
            {
                SearchHits.Add(new RowItem(hit.PacketId, FormatHit(hit)));
            }

            var truncated = search.Truncated ? $"（结果超过上限，已截断为 {SearchMaxResults} 条）" : string.Empty;
            StatusText = $"搜索“{SearchText}”命中 {search.Count} 条{truncated}；点击命中项查看包详情";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：搜索异常：{ex.Message}";
        }
    }

    /// <summary>获取指定包的协议树详情并更新 <see cref="DetailText"/>。</summary>
    public async Task InspectPacketAsync(long packetId, CancellationToken ct = default)
    {
        try
        {
            var result = await _packetDetail.ExecuteAsync(packetId, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("读取包详情", result.Error);
                return;
            }

            CurrentPacketId = packetId;
            LastInspectedDetail = result.Value;
            DetailText = _presentation.FormatDetail(result.Value);
            StatusText = $"包 #{result.Value.Sequence}：{result.Value.TopProtocol}/{result.Value.AppProtocol}，{result.Value.CapturedLength} 字节";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取包详情异常：{ex.Message}";
        }
    }

    /// <summary>导出当前会话（格式取 <see cref="Format"/>，路径取 <see cref="ExportPath"/>，空则落到临时目录）。</summary>
    public async Task ExportAsync(CancellationToken ct = default)
    {
        if (CurrentSessionId is not { } sessionId)
        {
            StatusText = "失败：请先选择会话。";
            return;
        }

        var format = ParseExportFormat(Format);
        var extension = format switch
        {
            ExportFormat.Har => "har",
            ExportFormat.Json => "json",
            ExportFormat.Csv => "csv",
            ExportFormat.Curl => "sh",
            ExportFormat.Markdown => "md",
            _ => "pcapng",
        };
        var outputPath = string.IsNullOrWhiteSpace(ExportPath)
            ? Path.Combine(Path.GetTempPath(), $"netlens-session-{sessionId}.{extension}")
            : ExportPath.Trim();

        try
        {
            var result = await _export.ExecuteAsync(sessionId, outputPath, format, null, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("导出", result.Error);
                return;
            }

            ExportPath = result.Value.OutputPath;
            StatusText = $"已导出 {result.Value.Format}：{result.Value.OutputPath}（{result.Value.ByteCount} 字节）";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：导出异常：{ex.Message}";
        }
    }

    /// <summary>导出指定包的传输层载荷（Hex / Base64 / Raw / Text），供详情坞字节视图「导出包载荷」使用。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="outputPath">输出文件路径。</param>
    /// <param name="format">载荷导出格式。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>导出成功返回 <c>true</c>；失败回写 <see cref="StatusText"/> 并返回 <c>false</c>。</returns>
    public async Task<bool> ExportPacketPayloadAsync(long packetId, string outputPath, PayloadExportFormat format, CancellationToken ct = default)
    {
        if (_exportPayload is null)
        {
            StatusText = "失败：未配置载荷导出用例。";
            return false;
        }

        try
        {
            var result = await _exportPayload.ExecutePacketAsync(packetId, format, outputPath, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("导出载荷", result.Error);
                return false;
            }

            var dto = result.Value;
            StatusText = $"已导出包 #{dto.TargetId} 载荷（{dto.Format}）：{dto.OutputPath}（{dto.PayloadBytes} 字节载荷，文件 {dto.FileBytes} 字节）";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：导出载荷异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>读取指定包的原始字节 Hex（详情坞字节查看器用）；失败时回写状态文本并返回 <c>null</c>。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="maxBytes">最多返回的字节数（缺省 <see cref="HexDumpFormatter.MaxBytes"/>）。</param>
    /// <param name="source">字节来源（缺省原始帧）。</param>
    /// <param name="offset">窗口起点（字节，相对来源起点）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<PacketHexDto?> LoadPacketHexAsync(long packetId, int maxBytes = HexDumpFormatter.MaxBytes, ByteViewSource source = ByteViewSource.RawFrame, int offset = 0, CancellationToken ct = default)
    {
        try
        {
            var result = await _packetHex.ExecuteAsync(packetId, maxBytes, ct, source, offset).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("读取包字节", result.Error);
                return null;
            }

            return result.Value;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取包字节异常：{ex.Message}";
            return null;
        }
    }

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>读取「包 + 字节来源」的选区备注（失败返回空列表，不打断字节视图）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<PacketNote>> LoadPacketNotesAsync(long packetId, ByteViewSource source, CancellationToken ct = default)
    {
        if (_notes is null)
        {
            return [];
        }

        try
        {
            var result = await _notes.ListAsync(packetId, source, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("读取备注", result.Error);
                return [];
            }

            return result.Value;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取备注异常：{ex.Message}";
            return [];
        }
    }

    /// <summary>添加选区备注；成功返回 <c>null</c>，失败返回原因（编辑条保留草稿）。</summary>
    /// <param name="anchor">锚点（包 + 来源 + 字节区间）。</param>
    /// <param name="text">备注文本。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string?> AddPacketNoteAsync(NoteAnchor anchor, string text, CancellationToken ct = default)
    {
        if (_notes is null)
        {
            return "备注功能未接入。";
        }

        try
        {
            var result = await _notes.AddAsync(anchor, text, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                StatusText = Failure("添加备注", result.Error);
                return result.Error?.Message ?? "备注保存失败。";
            }

            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：添加备注异常：{ex.Message}";
            return ex.Message;
        }
    }

    /// <summary>删除选区备注；成功返回 <c>null</c>，失败返回原因（由用例给出）。</summary>
    /// <param name="note">要删除的备注。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string?> RemovePacketNoteAsync(PacketNote note, CancellationToken ct = default)
    {
        if (_notes is null)
        {
            return "备注功能未接入。";
        }

        try
        {
            var result = await _notes.RemoveAsync(note, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                StatusText = Failure("删除备注", result.Error);
                return result.Error?.Message ?? "备注删除失败。";
            }

            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：删除备注异常：{ex.Message}";
            return ex.Message;
        }
    }

    /// <summary>备注变更（添加 / 删除）：详情坞据此按「包 + 来源」增量刷新。</summary>
    public event EventHandler<NoteChanged>? NotesChanged;

    private async Task LoadPacketsAsync(long sessionId, string? filter, CancellationToken ct)
    {
        try
        {
            var expression = string.IsNullOrWhiteSpace(filter) ? null : filter.Trim();
            var result = await _queryPackets.ExecuteAsync(sessionId, null, PacketPageSize, expression, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = Failure("查询包列表", result.Error);
                return;
            }

            var page = result.Value;
            Packets.Clear();
            PacketRows.ReplaceAll(page.Items);
            PacketRows.Flush();
            foreach (var row in page.Items)
            {
                Packets.Add(new RowItem(row.Id, FormatPacket(row)));
            }

            DetailText = "选择包列表中的一行查看协议树。";
            var more = page.HasMore ? $"（仅显示前 {PacketPageSize} 条，可用过滤表达式缩小范围）" : string.Empty;
            var filtered = expression is null ? string.Empty : $"（过滤：{expression}）";
            StatusText = $"会话 {sessionId}：{Packets.Count} 个包{more}{filtered}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：查询包列表异常：{ex.Message}";
        }
    }

    private static ExportFormat ParseExportFormat(string format) => format.ToLowerInvariant() switch
    {
        "har" => ExportFormat.Har,
        "json" => ExportFormat.Json,
        "csv" => ExportFormat.Csv,
        "curl" => ExportFormat.Curl,
        "md" or "markdown" => ExportFormat.Markdown,
        _ => ExportFormat.PcapNg,
    };

    private static string Failure(string action, ErrorInfo? error) =>
        $"失败：{action}：{error?.Message ?? "未知错误"}" + (string.IsNullOrWhiteSpace(error?.Hint) ? string.Empty : $"（{error!.Hint}）");

    private static string FormatSession(SessionDto session) =>
        $"#{session.Id} {session.Name}  [{session.Mode}/{session.State}]  {session.PacketCount} 包 / {session.ByteCount} 字节  {session.StartedAt.ToLocalTime():yyyy-MM-dd HH:mm:ss}";

    private static string FormatPacket(PacketRowDto row) =>
        $"#{row.Sequence,-6} {row.Timestamp.ToLocalTime():HH:mm:ss.fff}  {row.TopProtocol,-8} {row.AppProtocol,-8} {row.Direction,-6} len={row.CapturedLength,-5} {row.Verdict,-6} experts={row.ExpertCount}  {row.Flow ?? "-"}";

    private static string FormatHit(SearchHitDto hit)
    {
        var snippet = hit.Snippet.Replace('\r', ' ').Replace('\n', ' ');
        if (snippet.Length > 120)
        {
            snippet = snippet[..120] + "…";
        }

        return $"包 #{hit.Sequence}（ID {hit.PacketId}） {hit.Location} @{hit.Offset}+{hit.Length}：{snippet}";
    }
}

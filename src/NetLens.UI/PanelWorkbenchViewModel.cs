namespace NetLens.UI;

using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.Workspaces;
using NetLens.Services.Ai;
using NetLens.Services.Automation;
using NetLens.Services.Diagnostics;
using NetLens.Services.LocalServices;
using NetLens.Services.Query;
using NetLens.Services.Replay;
using NetLens.Services.Rules;
using NetLens.Services.Update;

/// <summary>
/// 面板工作台视图模型（UI 规范 §26.3 / §26.4）：面板清单、能力门控解析、布局记忆（激活 / 折叠 / 显隐）与日志快照。
/// 只做无界面状态编排，界面层据此渲染左栏分组与右栏三态内容；面板切换与不可用事件写 <c>WKS-1001</c> / <c>WKS-2002</c>。
/// </summary>
public sealed class PanelWorkbenchViewModel
{
    private readonly IWorkspacePanelRegistry _registry;
    private readonly WorkspaceLayoutService _layout;
    private readonly RingBufferLogSink _logs;
    private readonly ILogSink _logSink;
    private readonly IClock _clock;
    private readonly DiagnosticsService? _diagnostics;
    private readonly WorkspaceCapabilitySnapshot _capabilities;

    /// <summary>构造面板工作台视图模型。</summary>
    /// <param name="registry">面板注册表（显式注册，W1）。</param>
    /// <param name="layout">布局服务（单一事实源）。</param>
    /// <param name="logs">内存环形日志（日志面板读取）。</param>
    /// <param name="logSink">日志落点（写面板切换 / 不可用事件）。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="diagnostics">诊断服务（可选；提供时日志快照经其查询，筛选语义一致）。</param>
    /// <param name="rules">规则服务（可选；提供时改写类面板读写真实规则存储并支持试跑）。</param>
    /// <param name="query">会话查询服务（可选；提供时规则试跑可读取当前会话的 HTTP 事务）。</param>
    /// <param name="sender">发送器（可选；提供时发送器面板可真实发送 TCP / UDP）。</param>
    /// <param name="replay">重放服务（可选；提供时 HTTP 发送器面板可真实发送明文 http 请求）。</param>
    /// <param name="api">本地 API 服务（可选；提供时 API 面板可启停服务并显示端点目录与请求日志）。</param>
    /// <param name="mcp">本地 MCP 服务（可选；提供时 MCP 面板可启停 JSON-RPC 服务并生成配置片段）。</param>
    /// <param name="update">更新服务（可选；提供时更新面板可读取状态、切换渠道、检查更新与生成计划）。</param>
    /// <param name="hotSwap">热插拔服务（可选；提供时更新面板可列出可热插拔组件）。</param>
    /// <param name="ai">AI Provider 设置服务（可选；提供时 AI Provider 面板可编辑 Provider、Key 与测试连接）。</param>
    /// <param name="automation">自动化服务（可选；提供时 WebHook / 转发器面板可启停、测试并管理规则）。</param>
    /// <param name="composer">发送器服务（可选；提供时发送器面板经其校验、解析并发送 TCP / UDP）。</param>
    /// <param name="schemes">发送方案管理用例（可选；提供时发送器面板可保存 / 填入 / 删除发送方案）。</param>
    /// <param name="knowledge">包知识查询用例（可选；提供时知识面板可查特性 / 问答 / 字段帮助 / 学习路径）。</param>
    /// <param name="analyze">包分析用例（可选；提供时 AI 分析面板可做流式洞察）。</param>
    /// <param name="aiAssist">AI 辅助用例（可选；提供时 AI 分析面板可解释包与生成过滤建议）。</param>
    /// <param name="events">应用事件总线（可选；AI 分析面板据此接收流式洞察）。</param>
    public PanelWorkbenchViewModel(
        IWorkspacePanelRegistry registry,
        WorkspaceLayoutService layout,
        RingBufferLogSink logs,
        ILogSink logSink,
        IClock clock,
        DiagnosticsService? diagnostics = null,
        RuleService? rules = null,
        TrafficQueryService? query = null,
        IPacketSender? sender = null,
        ReplayService? replay = null,
        LocalApiService? api = null,
        McpServerService? mcp = null,
        UpdateService? update = null,
        HotSwapService? hotSwap = null,
        AiProviderSettingsService? ai = null,
        AutomationService? automation = null,
        ComposerService? composer = null,
        ManageSenderSchemesUseCase? schemes = null,
        QueryPacketKnowledgeUseCase? knowledge = null,
        AnalyzeTrafficUseCase? analyze = null,
        AiAssistUseCase? aiAssist = null,
        IAppEventBus? events = null)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(logs);
        ArgumentNullException.ThrowIfNull(logSink);
        ArgumentNullException.ThrowIfNull(clock);
        _registry = registry;
        _layout = layout;
        _logs = logs;
        _logSink = logSink;
        _clock = clock;
        _diagnostics = diagnostics;
        Rules = rules;
        Query = query;
        Sender = sender;
        Replay = replay;
        Api = api;
        Mcp = mcp;
        Update = update;
        HotSwap = hotSwap;
        Ai = ai;
        Automation = automation;
        Composer = composer;
        Schemes = schemes;
        Knowledge = knowledge;
        Analyze = analyze;
        AiAssist = aiAssist;
        Events = events;
        _capabilities = WorkspacePanelCatalog.CreateCapabilities();
        _layout.Track(_registry.All.Select(static panel => panel.Id));
    }

    /// <summary>规则服务（改写类面板的真实存储与试跑入口；未装配时为 <c>null</c>）。</summary>
    public RuleService? Rules { get; }

    /// <summary>会话查询服务（规则试跑读取当前会话事务；未装配时为 <c>null</c>）。</summary>
    public TrafficQueryService? Query { get; }

    /// <summary>发送器（发送器面板的真实发送入口；未装配时为 <c>null</c>）。</summary>
    public IPacketSender? Sender { get; }

    /// <summary>重放服务（HTTP 发送器面板的发送入口；未装配时为 <c>null</c>）。</summary>
    public ReplayService? Replay { get; }

    /// <summary>本地 API 服务（API 面板的启停与请求日志入口；未装配时为 <c>null</c>）。</summary>
    public LocalApiService? Api { get; }

    /// <summary>本地 MCP 服务（MCP 面板的启停与配置入口；未装配时为 <c>null</c>）。</summary>
    public McpServerService? Mcp { get; }

    /// <summary>更新服务（更新面板的状态 / 检查 / 计划入口；未装配时为 <c>null</c>）。</summary>
    public UpdateService? Update { get; }

    /// <summary>热插拔服务（更新面板的组件列表入口；未装配时为 <c>null</c>）。</summary>
    public HotSwapService? HotSwap { get; }

    /// <summary>AI Provider 设置服务（AI Provider 面板的配置 / Key / 测试入口；未装配时为 <c>null</c>）。</summary>
    public AiProviderSettingsService? Ai { get; }

    /// <summary>自动化服务（WebHook / 转发器面板的启停、接管域与规则入口；未装配时为 <c>null</c>）。</summary>
    public AutomationService? Automation { get; }

    /// <summary>发送器服务（发送器面板的校验、解析与发送入口；未装配时为 <c>null</c>）。</summary>
    public ComposerService? Composer { get; }

    /// <summary>发送方案管理用例（发送器面板的方案保存 / 填入 / 删除入口；未装配时为 <c>null</c>）。</summary>
    public ManageSenderSchemesUseCase? Schemes { get; }

    /// <summary>包知识查询用例（知识面板的查询入口；未装配时为 <c>null</c>）。</summary>
    public QueryPacketKnowledgeUseCase? Knowledge { get; }

    /// <summary>包分析用例（AI 分析面板的流式洞察入口；未装配时为 <c>null</c>）。</summary>
    public AnalyzeTrafficUseCase? Analyze { get; }

    /// <summary>AI 辅助用例（AI 分析面板的包解释 / 过滤建议入口；未装配时为 <c>null</c>）。</summary>
    public AiAssistUseCase? AiAssist { get; }

    /// <summary>应用事件总线（AI 分析面板接收流式洞察；未装配时为 <c>null</c>）。</summary>
    public IAppEventBus? Events { get; }

    /// <summary>全部面板（按分组 → 顺序 → Id 排序）。</summary>
    public IReadOnlyList<WorkspacePanelDescriptor> Panels => _registry.All;

    /// <summary>布局服务（激活面板 / 分组折叠 / 显隐的读写入口）。</summary>
    public WorkspaceLayoutService Layout => _layout;

    /// <summary>当前能力快照。</summary>
    public WorkspaceCapabilitySnapshot Capabilities => _capabilities;

    /// <summary>状态栏文本。</summary>
    public string StatusText => $"面板工作台 · {Panels.Count} 个面板 · 分组 / 能力门控 / 布局记忆";

    /// <summary>当前激活面板 Id（空表示未记录）。</summary>
    public string ActivePanelId
    {
        get => _layout.ActivePanelId;
        set => _layout.ActivePanelId = value;
    }

    /// <summary>解析面板可用性（仅展示门控，不替代用例校验，W2）。</summary>
    /// <param name="panelId">面板 Id。</param>
    /// <param name="hasSelection">当前是否有选中的包 / 会话。</param>
    public WorkspacePanelAvailability Resolve(string panelId, bool hasSelection) =>
        _registry.Resolve(panelId, _capabilities, hasSelection);

    /// <summary>按 Id 查找面板描述符。</summary>
    /// <param name="panelId">面板 Id。</param>
    public WorkspacePanelDescriptor? Find(string panelId) => _registry.Find(panelId);

    /// <summary>面板是否可见（布局记忆）。</summary>
    /// <param name="panelId">面板 Id。</param>
    public bool IsPanelVisible(string panelId) => _layout.IsPanelVisible(panelId);

    /// <summary>记住面板显隐。</summary>
    /// <param name="panelId">面板 Id。</param>
    /// <param name="visible">是否可见。</param>
    public bool SetPanelVisible(string panelId, bool visible) => _layout.SetPanelVisible(panelId, visible);

    /// <summary>分组是否折叠（布局记忆）。</summary>
    /// <param name="group">分组。</param>
    public bool IsGroupCollapsed(WorkspacePanelGroup group) => _layout.IsGroupCollapsed(group);

    /// <summary>记住分组折叠状态。</summary>
    /// <param name="group">分组。</param>
    /// <param name="collapsed">是否折叠。</param>
    public bool SetGroupCollapsed(WorkspacePanelGroup group, bool collapsed) =>
        _layout.SetGroupCollapsed(group, collapsed);

    /// <summary>当前环形日志缓存条数。</summary>
    public int LogCount => _logs.Count;

    /// <summary>
    /// 取日志快照（时间升序，最多 <paramref name="max"/> 条）：
    /// <paramref name="minLevel"/> 为最低等级；<paramref name="source"/> 匹配事件码前缀或分类子串；<paramref name="search"/> 匹配消息 / 事件码 / 分类。
    /// </summary>
    /// <param name="minLevel">最低等级（缺省 Trace，即不过滤）。</param>
    /// <param name="source">来源筛选（事件码前缀如 <c>WKS</c>，或分类子串；空不过滤）。</param>
    /// <param name="search">关键字（空不过滤）。</param>
    /// <param name="max">最多条数。</param>
    public IReadOnlyList<LogEntry> SnapshotLogs(
        LogLevel minLevel = LogLevel.Trace,
        string? source = null,
        string? search = null,
        int max = 500)
    {
        if (_diagnostics is not null)
        {
            return _diagnostics.QueryLogs(new LogQuery(MinLevel: minLevel, Source: source, Text: search, Max: max));
        }

        var prefix = string.IsNullOrWhiteSpace(source) ? null : source.Trim();
        var keyword = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        return _logs.Snapshot(
            entry => entry.Level >= minLevel
                && (prefix is null
                    || entry.EventId.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    || entry.Category.Contains(prefix, StringComparison.OrdinalIgnoreCase))
                && (keyword is null
                    || entry.Message.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || entry.EventId.Contains(keyword, StringComparison.OrdinalIgnoreCase)
                    || entry.Category.Contains(keyword, StringComparison.OrdinalIgnoreCase)),
            max);
    }

    /// <summary>记录一次面板切换（<c>WKS-1001</c> Debug，仅面板 Id 与门控结果，不记内容）。</summary>
    /// <param name="panel">面板描述符。</param>
    /// <param name="availability">解析后的可用性。</param>
    public void ReportPanelSwitched(WorkspacePanelDescriptor panel, WorkspacePanelAvailability availability)
    {
        ArgumentNullException.ThrowIfNull(panel);
        _logSink.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Debug,
            "NetLens.UI.Panels",
            LogEvents.WorkspacePanelSwitched,
            $"面板切换：{panel.Id}（{AvailabilityLabel(availability)}）"));
    }

    /// <summary>记录一次面板不可用（<c>WKS-2002</c> Warn）。</summary>
    /// <param name="panel">面板描述符。</param>
    /// <param name="availability">解析后的可用性。</param>
    public void ReportPanelUnavailable(WorkspacePanelDescriptor panel, WorkspacePanelAvailability availability)
    {
        ArgumentNullException.ThrowIfNull(panel);
        _logSink.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Warn,
            "NetLens.UI.Panels",
            LogEvents.WorkspacePanelUnavailable,
            $"面板不可用：{panel.Id}（{AvailabilityLabel(availability)}）"));
    }

    /// <summary>可用性中文标签（左栏状态与不可用页共用）。</summary>
    /// <param name="availability">可用性。</param>
    public static string AvailabilityLabel(WorkspacePanelAvailability availability) => availability switch
    {
        WorkspacePanelAvailability.Available => "可用",
        WorkspacePanelAvailability.RequiresSelection => "需选中",
        WorkspacePanelAvailability.RequiresCapability => "能力未启用",
        WorkspacePanelAvailability.RequiresModule => "模块未加载",
        _ => "已隐藏",
    };

    /// <summary>不可用原因与下一步提示（三态里的 empty / error 文案，W3 / W6）。</summary>
    /// <param name="panel">面板描述符。</param>
    /// <param name="availability">解析后的可用性。</param>
    public static string DescribeUnavailable(WorkspacePanelDescriptor panel, WorkspacePanelAvailability availability)
    {
        ArgumentNullException.ThrowIfNull(panel);
        return availability switch
        {
            WorkspacePanelAvailability.RequiresSelection => $"「{panel.Title}」需要先选中一条封包或会话：从上方列表选择一条包即可查看。",
            WorkspacePanelAvailability.RequiresModule => $"「{panel.Title}」需要模块 {panel.ModuleId}，当前宿主尚未加载该模块（未安装 / 可下载）。",
            WorkspacePanelAvailability.RequiresCapability => $"「{panel.Title}」需要能力 {panel.RequiredCapability}，当前宿主未启用；可在协议工具箱或配置中心查看现有能力。",
            WorkspacePanelAvailability.Hidden => $"「{panel.Title}」当前已隐藏；可在配置中心重新勾选显示。",
            _ => string.Empty,
        };
    }
}

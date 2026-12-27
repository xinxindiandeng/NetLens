namespace NetLens.UI;

using NetLens.Kernel.Workspaces;
using NetLens.UI.Services;

/// <summary>
/// 工作台面板清单（UI 规范 §26.4，7 组 23 面板）：组合根显式注册（W1，无反射），
/// 分组顺序固定、不随能力动态增删；能力 / 模块 / 选中门控由 <see cref="WorkspacePanelRegistry.Resolve"/> 解析。
/// </summary>
internal static class WorkspacePanelCatalog
{
    /// <summary>当前桌面宿主已接线的功能键（面板 <c>RequiredCapability</c> 命中这些键才可用）。</summary>
    public static readonly string[] Features =
    [
        "toolbox",
        "notes",
        "hex",
        "sessions",
        "capture",
        "stats",
        "compare",
        "knowledge",
        "log",
        "home",
        "decoder",
        "values",
        "rules",
        "composer",
        "http-composer",
        "api",
        "mcp",
        "update",
        "ai",
        "webhook",
        "forwarder",
    ];

    /// <summary>当前已加载模块 Id（与各 <c>*Module</c> 描述符一致）。</summary>
    public static readonly string[] Modules =
    [
        "capture",
        "classification",
        "dissection",
        "filtering",
        "flows",
        "storage",
        "tshark",
        "rules",
        "api",
        "mcp",
        "update",
        "ai",
        "automation",
        "knowledge",
    ];

    /// <summary>全部面板描述符（§26.4：7 组 23 面板；knowledge 为 v3.70、analysis 为 v3.90 新增）。</summary>
    public static IReadOnlyList<WorkspacePanelDescriptor> Descriptors { get; } =
    [
        // 检查（Inspect）
        new("detail", "详情", "search", 10, WorkspacePanelGroup.Inspect, null, null, WorkspacePanelPlacement.Dock, MobileAvailable: true) { NeedsSelection = true },
        new("packet", "封包", "cube", 20, WorkspacePanelGroup.Inspect, null, "hex", WorkspacePanelPlacement.Dock, MobileAvailable: true) { NeedsSelection = true },

        // 改写（Modify）
        new("intercept", "拦截器", "sliders", 10, WorkspacePanelGroup.Modify, "rules", "rules", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("modifier", "修改器", "sliders", 20, WorkspacePanelGroup.Modify, "rules", "rules", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("responder", "回复器", "send", 30, WorkspacePanelGroup.Modify, "rules", "rules", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("redirect", "重定向", "share", 40, WorkspacePanelGroup.Modify, "rules", "rules", WorkspacePanelPlacement.Dock, MobileAvailable: false),

        // 发送（Send）
        new("composer", "发送器", "send", 10, WorkspacePanelGroup.Send, null, "composer", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("http-composer", "HTTP 发送器", "send", 20, WorkspacePanelGroup.Send, null, "http-composer", WorkspacePanelPlacement.Dock, MobileAvailable: false),

        // 分析（Analyze）
        new("values", "取值器", "cube", 10, WorkspacePanelGroup.Analyze, null, "values", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("stats", "流量统计", "diag", 20, WorkspacePanelGroup.Analyze, null, "stats", WorkspacePanelPlacement.Dock, MobileAvailable: true),
        new("compare", "封包比对", "share", 30, WorkspacePanelGroup.Analyze, null, "compare", WorkspacePanelPlacement.Dock, MobileAvailable: true),
        new("knowledge", "知识助手", "cube", 40, WorkspacePanelGroup.Analyze, "knowledge", "knowledge", WorkspacePanelPlacement.Dock, MobileAvailable: true),
        new("analysis", "AI 分析", "diag", 50, WorkspacePanelGroup.Analyze, "ai", "ai", WorkspacePanelPlacement.Dock, MobileAvailable: true),

        // 工具（Tool）
        new("decoder", "解码器", "cube", 10, WorkspacePanelGroup.Tool, null, "decoder", WorkspacePanelPlacement.Dock, MobileAvailable: true),
        new("toolbox", "工具箱", "sliders", 20, WorkspacePanelGroup.Tool, null, "toolbox", WorkspacePanelPlacement.Dock, MobileAvailable: true),

        // 服务（Service）
        new("log", "日志", "clock", 10, WorkspacePanelGroup.Service, null, "log", WorkspacePanelPlacement.Dock, MobileAvailable: true),
        new("api", "API", "gear", 20, WorkspacePanelGroup.Service, "api", "api", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("webhook", "WebHook", "share", 30, WorkspacePanelGroup.Service, "automation", "webhook", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("forwarder", "转发器", "send", 40, WorkspacePanelGroup.Service, "automation", "forwarder", WorkspacePanelPlacement.Dock, MobileAvailable: false),

        // 系统（System）
        new("mcp", "MCP", "cube", 10, WorkspacePanelGroup.System, "mcp", "mcp", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("update", "更新", "share", 20, WorkspacePanelGroup.System, "update", "update", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("ai", "AI Provider", "sliders", 25, WorkspacePanelGroup.System, "ai", "ai", WorkspacePanelPlacement.Dock, MobileAvailable: false),
        new("home", "主页", "apps", 30, WorkspacePanelGroup.System, null, "home", WorkspacePanelPlacement.Dock, MobileAvailable: true),
    ];

    /// <summary>构建显式注册表（W1）。</summary>
    public static WorkspacePanelRegistry CreateRegistry() => new(Descriptors);

    /// <summary>抓取当前宿主能力快照（宿主形态 + 已接线功能键 + 已加载模块）。</summary>
    public static WorkspaceCapabilitySnapshot CreateCapabilities() =>
        WorkspaceCapabilitySnapshot.Capture(Features, Modules);

    /// <summary>转为 UI 面板描述（供配置中心「工作区面板」分区统一显隐，§26.3）。</summary>
    /// <param name="panel">Kernel 面板描述符。</param>
    public static UiPanelDescriptor ToUiPanel(WorkspacePanelDescriptor panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        return new UiPanelDescriptor(
            panel.Id,
            panel.Title,
            "工作区面板",
            Visible: true,
            panel.Group,
            panel.Order,
            panel.IconKey,
            panel.ModuleId,
            panel.RequiredCapability,
            panel.Placement,
            panel.MobileAvailable,
            panel.Closeable,
            panel.DefaultWidth,
            panel.NeedsSelection);
    }

    /// <summary>分组中文标题（左侧分组列表用）。</summary>
    /// <param name="group">分组。</param>
    public static string GroupLabel(WorkspacePanelGroup group) => group switch
    {
        WorkspacePanelGroup.Inspect => "检查",
        WorkspacePanelGroup.Modify => "改写",
        WorkspacePanelGroup.Send => "发送",
        WorkspacePanelGroup.Analyze => "分析",
        WorkspacePanelGroup.Tool => "工具",
        WorkspacePanelGroup.Service => "服务",
        _ => "系统",
    };
}

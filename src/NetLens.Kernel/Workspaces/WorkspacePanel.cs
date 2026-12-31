namespace NetLens.Kernel.Workspaces;

/// <summary>工作台面板分组（UI 规范 §26.3，左侧分组顺序固定，不随能力动态增删）。</summary>
public enum WorkspacePanelGroup
{
    /// <summary>检查（详情 / 封包）。</summary>
    Inspect,

    /// <summary>改写（拦截器 / 修改器 / 回复器 / 重定向）。</summary>
    Modify,

    /// <summary>发送（发送器 / HTTP 发送器）。</summary>
    Send,

    /// <summary>分析（取值器 / 流量统计 / 封包比对）。</summary>
    Analyze,

    /// <summary>工具（解码器 / 工具箱）。</summary>
    Tool,

    /// <summary>服务（日志 / API / WebHook / 转发器）。</summary>
    Service,

    /// <summary>系统（MCP / 更新 / 主页）。</summary>
    System,
}

/// <summary>面板呈现位置（桌面坞 / 主区 / 独立工具窗 / 移动端底部面板）。</summary>
public enum WorkspacePanelPlacement
{
    /// <summary>右侧功能坞。</summary>
    Dock,

    /// <summary>主区页面。</summary>
    Primary,

    /// <summary>独立工具窗。</summary>
    ToolWindow,

    /// <summary>移动端底部面板。</summary>
    MobileSheet,
}

/// <summary>面板可用性解析结果（仅用于展示；执行时用例仍重新校验能力与权限，W2）。</summary>
public enum WorkspacePanelAvailability
{
    /// <summary>可用。</summary>
    Available,

    /// <summary>需要先选中包 / 会话。</summary>
    RequiresSelection,

    /// <summary>宿主能力不可用（<c>RequiredCapability</c> 未满足）。</summary>
    RequiresCapability,

    /// <summary>依赖模块未安装（<c>ModuleId</c> 未加载）。</summary>
    RequiresModule,

    /// <summary>未注册（面板不存在）。</summary>
    Hidden,
}

/// <summary>
/// 工作台面板描述符（UI 规范 §26.3）：显式注册，禁止反射扫描（W1）。
/// </summary>
/// <param name="Id">稳定面板 Id（如 <c>detail</c> / <c>toolbox</c>）。</param>
/// <param name="Title">显示标题。</param>
/// <param name="IconKey">图标键（与 UI 图标表一致）。</param>
/// <param name="Order">同组内排序序号（升序）。</param>
/// <param name="Group">分组。</param>
/// <param name="ModuleId">触发懒加载的模块 Id（<c>null</c> = 内核 / UI 自带）。</param>
/// <param name="RequiredCapability">所需运行时能力键（如 <c>breakpoint</c> / <c>webhook</c>，<c>null</c> = 无要求）。</param>
/// <param name="Placement">呈现位置。</param>
/// <param name="MobileAvailable">移动端是否可用（W5）。</param>
/// <param name="Closeable">是否允许关闭（不可关闭的面板始终可见）。</param>
/// <param name="DefaultWidth">默认宽度（dp）。</param>
public sealed record WorkspacePanelDescriptor(
    string Id,
    string Title,
    string IconKey,
    int Order,
    WorkspacePanelGroup Group,
    string? ModuleId,
    string? RequiredCapability,
    WorkspacePanelPlacement Placement,
    bool MobileAvailable,
    bool Closeable = true,
    int DefaultWidth = 320)
{
    /// <summary>是否要求先选中包 / 会话（为 <c>true</c> 且当前无选中时解析为 <see cref="WorkspacePanelAvailability.RequiresSelection"/>）。</summary>
    public bool NeedsSelection { get; init; }
}

/// <summary>
/// 工作区布局状态（UI 规范 §26.2 / §26.3，单一事实源）：面板显隐、宽度、激活面板、分组折叠与筛选预设。
/// <see cref="VisiblePanelIds"/> 为空表示「尚未记录显隐，全部按默认可见」；非空时即当前可见面板集合。
/// </summary>
/// <param name="VisiblePanelIds">可见面板 Id 集合（空 = 默认全部可见）。</param>
/// <param name="ActivePanelId">当前激活面板 Id（空 = 默认）。</param>
/// <param name="PanelWidths">面板宽度（键 <see cref="WorkspaceLayoutDefaults.DockWidthKey"/> 为详情坞共享宽度）。</param>
/// <param name="CollapsedGroups">分组折叠状态（键为 <see cref="WorkspacePanelGroup"/> 名称）。</param>
/// <param name="FilterPresetId">最近使用的筛选预设 Id。</param>
/// <param name="SchemaVersion">布局文件 Schema 版本（不一致时回退默认布局，W8）。</param>
public sealed record WorkspaceLayoutState(
    IReadOnlyList<string> VisiblePanelIds,
    string ActivePanelId,
    IReadOnlyDictionary<string, int> PanelWidths,
    IReadOnlyDictionary<string, bool> CollapsedGroups,
    string? FilterPresetId,
    int SchemaVersion)
{
    /// <summary>当前布局 Schema 版本。</summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>默认布局（未记录任何显隐与宽度）。</summary>
    public static WorkspaceLayoutState Default { get; } = new(
        [],
        string.Empty,
        new Dictionary<string, int>(StringComparer.Ordinal),
        new Dictionary<string, bool>(StringComparer.Ordinal),
        null,
        CurrentSchemaVersion);
}

/// <summary>布局默认值与夹取规则（坞宽沿用原型默认 274 px，最小 200、上限 720）。</summary>
public static class WorkspaceLayoutDefaults
{
    /// <summary>详情坞共享宽度在 <see cref="WorkspaceLayoutState.PanelWidths"/> 中的键。</summary>
    public const string DockWidthKey = "dock";

    /// <summary>默认坞宽（px，原型取值）。</summary>
    public const double DefaultDockWidth = 274;

    /// <summary>坞最小宽度（px）。</summary>
    public const double MinDockWidth = 200;

    /// <summary>坞宽度记忆上限（px）：再宽主区就没法看了。</summary>
    public const double MaxDockWidth = 720;

    /// <summary>坞宽随窗口增长的上限（px）：默认宽度下放大的天花板。</summary>
    public const double ResponsiveDockWidthCap = 420;

    /// <summary>
    /// 计算坞的实际显示宽度：用户拖拽过（不等于默认值）时原样返回；
    /// 仍是默认值时按窗口宽度的 22% 增长，夹在默认值与 <see cref="ResponsiveDockWidthCap"/> 之间。
    /// </summary>
    /// <param name="preferred">记忆 / 拖拽得到的坞宽（px）。</param>
    /// <param name="windowWidth">窗口可用宽度（px）。</param>
    public static double ResponsiveDockWidth(double preferred, double windowWidth)
    {
        if (Math.Abs(ClampDockWidth(preferred) - DefaultDockWidth) > 0.5)
        {
            return ClampDockWidth(preferred);
        }

        return ClampDockWidth(Math.Round(Math.Clamp(windowWidth * 0.22, DefaultDockWidth, ResponsiveDockWidthCap)));
    }

    /// <summary>解析坞宽：空 / 非数字回默认，越界夹到 <see cref="MinDockWidth"/>–<see cref="MaxDockWidth"/> 并取整。</summary>
    /// <param name="raw">原始文本或数值的字符串形式。</param>
    public static double ParseDockWidth(string? raw) =>
        double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var width)
            ? ClampDockWidth(width)
            : DefaultDockWidth;

    /// <summary>夹取并取整坞宽。</summary>
    /// <param name="width">目标宽度（px）。</param>
    public static double ClampDockWidth(double width) =>
        Math.Round(Math.Clamp(width, MinDockWidth, MaxDockWidth));

    /// <summary>夹取并取整坞宽为整数像素（落盘用）。</summary>
    /// <param name="width">目标宽度（px）。</param>
    public static int ClampDockWidthInt(double width) => (int)ClampDockWidth(width);
}

namespace NetLens.Kernel.Menus;

using NetLens.Kernel.Binary;

/// <summary>菜单作用目标（§3.9 / §24.1）。</summary>
public enum ContextMenuTargetKind
{
    /// <summary>包列表行。</summary>
    PacketRow,

    /// <summary>包载荷字节选区。</summary>
    PacketPayloadSelection,

    /// <summary>协议字段节点。</summary>
    ProtocolField,

    /// <summary>应用标签（chip）。</summary>
    AppChip,

    /// <summary>会话 / 事务行。</summary>
    ExchangeRow,

    /// <summary>流列表项。</summary>
    FlowItem,

    /// <summary>会话列表项。</summary>
    SessionItem,

    /// <summary>规则列表项。</summary>
    RuleItem,

    /// <summary>插件列表项。</summary>
    PluginItem,
}

/// <summary>菜单触发方式（平台无关）。</summary>
public enum ContextMenuTrigger
{
    /// <summary>鼠标右键 / 触控板双指 / macOS Ctrl+Click。</summary>
    SecondaryClick,

    /// <summary>触屏长按（≥ <see cref="ContextMenuOptions.LongPressMs"/>）。</summary>
    LongPress,

    /// <summary>键盘 Menu 键 / Shift+F10 / macOS Ctrl+F2。</summary>
    Keyboard,

    /// <summary><c>⋯</c> 溢出按钮（兜底入口）。</summary>
    OverflowButton,
}

/// <summary>目标描述（不可变）。</summary>
/// <param name="Kind">目标种类。</param>
/// <param name="PacketId">包 Id（可空）。</param>
/// <param name="ExchangeId">事务 Id（可空）。</param>
/// <param name="FlowId">流 Id（可空）。</param>
/// <param name="AppId">应用 Id（可空）。</param>
/// <param name="Selection">字节选区（仅 <see cref="ContextMenuTargetKind.PacketPayloadSelection"/>）。</param>
/// <param name="FieldFilterName">字段过滤名（仅协议字段目标）。</param>
/// <param name="Attributes">附加属性（只读键值，用于可用性判断，如 <c>hasFlow</c>、<c>hasCurl</c>）。</param>
public sealed record ContextMenuTarget(
    ContextMenuTargetKind Kind,
    long? PacketId = null,
    long? ExchangeId = null,
    long? FlowId = null,
    string? AppId = null,
    ByteSelection? Selection = null,
    string? FieldFilterName = null,
    IReadOnlyDictionary<string, string>? Attributes = null);

/// <summary>菜单分组与固定排序（值越小越靠前）。</summary>
public enum ContextMenuSection
{
    /// <summary>查看 / 打开。</summary>
    Primary = 0,

    /// <summary>分析 / 知识。</summary>
    Inspect = 10,

    /// <summary>备注 / 改包。</summary>
    Modify = 20,

    /// <summary>筛选 / 追踪。</summary>
    Filter = 30,

    /// <summary>复制。</summary>
    Copy = 40,

    /// <summary>导出。</summary>
    Export = 50,

    /// <summary>插件贡献（恒在核心项之后）。</summary>
    Plugin = 60,

    /// <summary>危险操作（仅核心，插件禁用）。</summary>
    Danger = 90,
}

/// <summary>菜单项可用性。</summary>
public enum ContextMenuItemState
{
    /// <summary>可用。</summary>
    Enabled,

    /// <summary>禁用（必须带 <see cref="ContextMenuItem.DisabledReason"/>）。</summary>
    Disabled,

    /// <summary>隐藏（不进入最终模型）。</summary>
    Hidden,

    /// <summary>已勾选且可用。</summary>
    Checked,

    /// <summary>已勾选但禁用。</summary>
    CheckedDisabled,
}

/// <summary>菜单项（不可变 record）。</summary>
/// <param name="CommandId">命令 Id（对应 <c>ContextMenuCommandCatalog</c>）。</param>
/// <param name="Label">显示文案。</param>
/// <param name="Section">分组。</param>
/// <param name="Order">组内顺序（小值先）。</param>
/// <param name="IconKey">图标键（可空）。</param>
/// <param name="Shortcut">快捷键展示文本（可空，仅展示）。</param>
/// <param name="State">可用性状态。</param>
/// <param name="DisabledReason">禁用原因（<see cref="ContextMenuItemState.Disabled"/> / <see cref="ContextMenuItemState.CheckedDisabled"/> 必须提供）。</param>
/// <param name="IsDangerous">是否危险操作（执行前需二次确认）。</param>
/// <param name="Children">子菜单项（最多 1 层）。</param>
/// <param name="Owner">贡献者（<c>core</c> 或插件 Id）。</param>
public sealed record ContextMenuItem(
    string CommandId,
    string Label,
    ContextMenuSection Section,
    int Order = 0,
    string? IconKey = null,
    string? Shortcut = null,
    ContextMenuItemState State = ContextMenuItemState.Enabled,
    string? DisabledReason = null,
    bool IsDangerous = false,
    IReadOnlyList<ContextMenuItem>? Children = null,
    string Owner = ContextMenuOptions.CoreOwner);

/// <summary>构建结果（服务层 <c>ContextMenuService.BuildAsync</c> 产出）。</summary>
/// <param name="Target">目标。</param>
/// <param name="Trigger">触发方式。</param>
/// <param name="Items">最终菜单项（已去重、排序、裁剪）。</param>
/// <param name="Degraded">插件 provider 失败 / 超时 / 截断时为 true。</param>
/// <param name="Warnings">构建警告。</param>
public sealed record ContextMenuModel(
    ContextMenuTarget Target,
    ContextMenuTrigger Trigger,
    IReadOnlyList<ContextMenuItem> Items,
    bool Degraded = false,
    IReadOnlyList<string>? Warnings = null)
{
    /// <summary>构建警告（非空列表）。</summary>
    public IReadOnlyList<string> EffectiveWarnings => Warnings ?? [];
}

/// <summary>预算与上限（默认值可配置，§24.1）。</summary>
/// <param name="LongPressMs">触屏长按判定毫秒数。</param>
/// <param name="CoreBudgetMs">核心 provider 预算（毫秒）。</param>
/// <param name="PluginBudgetMs">插件 provider 合计预算（毫秒）。</param>
/// <param name="MaxCoreItems">核心项上限。</param>
/// <param name="MaxPluginItems">单插件项上限。</param>
/// <param name="MaxSubMenuDepth">子菜单最大深度。</param>
/// <param name="MaxLabelChars">文案最大字符数。</param>
/// <param name="MaxPluginCommandTimeoutMs">插件命令执行超时（毫秒）。</param>
public sealed record ContextMenuOptions(
    int LongPressMs = 500,
    int CoreBudgetMs = 5,
    int PluginBudgetMs = 20,
    int MaxCoreItems = 24,
    int MaxPluginItems = 6,
    int MaxSubMenuDepth = 1,
    int MaxLabelChars = 40,
    int MaxPluginCommandTimeoutMs = 2000)
{
    /// <summary>核心贡献者标识。</summary>
    public const string CoreOwner = "core";
}

/// <summary>与窗口 / 屏幕无关的弹层锚点（视口坐标）。</summary>
/// <param name="X">锚点 X。</param>
/// <param name="Y">锚点 Y。</param>
/// <param name="TriggerBounds">触发元素矩形（可空）。</param>
/// <param name="PreferredPlacements">优先弹出方向。</param>
public sealed record UiAnchor(
    double X,
    double Y,
    UiRect? TriggerBounds = null,
    UiEdge PreferredPlacements = UiEdge.Bottom | UiEdge.Right);

/// <summary>视口矩形。</summary>
/// <param name="X">左上 X。</param>
/// <param name="Y">左上 Y。</param>
/// <param name="Width">宽。</param>
/// <param name="Height">高。</param>
public readonly record struct UiRect(double X, double Y, double Width, double Height);

/// <summary>弹层弹出方向（可组合）。</summary>
[Flags]
public enum UiEdge
{
    /// <summary>无。</summary>
    None = 0,

    /// <summary>上方。</summary>
    Top = 1,

    /// <summary>下方。</summary>
    Bottom = 2,

    /// <summary>左侧。</summary>
    Left = 4,

    /// <summary>右侧。</summary>
    Right = 8,
}

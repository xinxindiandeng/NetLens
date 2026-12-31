namespace NetLens.Services.ContextMenu;

using NetLens.Kernel.Menus;

/// <summary>核心 provider 共用的小工具：按命令目录构造菜单项、读取目标属性与模块可用性。</summary>
internal static class CoreMenuItems
{
    /// <summary>按命令目录构造菜单项（目录未登记的 Id 抛 <see cref="InvalidOperationException"/>）。</summary>
    /// <param name="commandId">命令 Id。</param>
    /// <param name="order">组内顺序。</param>
    /// <param name="enabled">是否可用（false 时置 <see cref="ContextMenuItemState.Disabled"/> 并带原因）。</param>
    /// <param name="disabledReason">禁用原因。</param>
    /// <param name="label">覆盖文案（可空，用目录默认文案）。</param>
    /// <param name="icon">图标键（可空）。</param>
    /// <param name="shortcut">覆盖快捷键（可空，用目录默认快捷键）。</param>
    /// <param name="state">覆盖状态（可空，如 <see cref="ContextMenuItemState.Checked"/>）。</param>
    public static ContextMenuItem Build(
        string commandId,
        int order,
        bool enabled = true,
        string? disabledReason = null,
        string? label = null,
        string? icon = null,
        string? shortcut = null,
        ContextMenuItemState? state = null)
    {
        if (!ContextMenuCommandCatalog.TryGet(commandId, out var info))
        {
            throw new InvalidOperationException($"上下文菜单命令未登记：{commandId}");
        }

        var effectiveState = state ?? (enabled ? ContextMenuItemState.Enabled : ContextMenuItemState.Disabled);
        return new ContextMenuItem(
            info.CommandId,
            label ?? info.DefaultLabel,
            info.Section,
            order,
            icon,
            shortcut ?? info.DefaultShortcut,
            effectiveState,
            enabled ? null : disabledReason,
            info.IsDangerous);
    }

    /// <summary>读取目标属性（不存在返回 <c>null</c>）。</summary>
    /// <param name="ctx">菜单上下文。</param>
    /// <param name="key">属性键。</param>
    public static string? Attr(ContextMenuContext ctx, string key) =>
        ctx.Target.Attributes is { } attributes && attributes.TryGetValue(key, out var value) ? value : null;

    /// <summary>属性是否等于 <c>"true"</c>（忽略大小写）。</summary>
    /// <param name="ctx">菜单上下文。</param>
    /// <param name="key">属性键。</param>
    public static bool IsTrue(ContextMenuContext ctx, string key) =>
        string.Equals(Attr(ctx, key), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>属性是否不等于 <c>"false"</c>（缺省为 true）。</summary>
    /// <param name="ctx">菜单上下文。</param>
    /// <param name="key">属性键。</param>
    public static bool IsNotFalse(ContextMenuContext ctx, string key) =>
        !string.Equals(Attr(ctx, key), "false", StringComparison.OrdinalIgnoreCase);

    /// <summary>模块是否已加载（忽略大小写）。</summary>
    /// <param name="ctx">菜单上下文。</param>
    /// <param name="moduleId">模块 Id（如 <c>knowledge</c>、<c>ai</c>、<c>rules</c>）。</param>
    public static bool HasModule(ContextMenuContext ctx, string moduleId) =>
        ctx.LoadedModules.Any(item => string.Equals(item, moduleId, StringComparison.OrdinalIgnoreCase));
}

/// <summary>核心 provider：包列表行（PacketRow，优先级 10）。</summary>
public sealed class PacketContextMenuProvider : IContextMenuProvider
{
    /// <inheritdoc />
    public string Id => "core.packet";

    /// <inheritdoc />
    public int Priority => 10;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ContextMenuItem>> ContributeAsync(ContextMenuContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();
        if (ctx.Target.Kind != ContextMenuTargetKind.PacketRow)
        {
            return ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>([]);
        }

        var hasPayload = CoreMenuItems.IsNotFalse(ctx, "hasPayload");
        var writable = CoreMenuItems.IsNotFalse(ctx, "writable");
        var persisted = CoreMenuItems.IsNotFalse(ctx, "persisted");
        var bookmarked = CoreMenuItems.IsTrue(ctx, "bookmarked");
        var hasCurl = CoreMenuItems.IsTrue(ctx, "hasCurl");
        var hasFlow = CoreMenuItems.IsTrue(ctx, "hasFlow");
        var hasApp = !string.IsNullOrWhiteSpace(ctx.Target.AppId ?? CoreMenuItems.Attr(ctx, "app"));
        var hasProtocol = !string.IsNullOrWhiteSpace(CoreMenuItems.Attr(ctx, "protocol"));
        var knowledge = CoreMenuItems.HasModule(ctx, "knowledge");
        var ai = CoreMenuItems.HasModule(ctx, "ai") || CoreMenuItems.IsTrue(ctx, "offlineAnalysis");
        var rules = CoreMenuItems.HasModule(ctx, "rules");

        IReadOnlyList<ContextMenuItem> items =
        [
            CoreMenuItems.Build("packet.open.detail", 0, icon: "search"),
            CoreMenuItems.Build("packet.binary.open", 1, hasPayload, "仅元数据可用（原始字节不可读）。", icon: "cube"),
            CoreMenuItems.Build(
                "packet.bookmark.toggle",
                2,
                writable,
                "当前会话只读，无法修改书签。",
                label: bookmarked ? "移除书签" : "添加书签",
                icon: "check",
                state: bookmarked ? ContextMenuItemState.Checked : null),
            CoreMenuItems.Build("packet.knowledge.query", 0, knowledge, "知识模块未加载，请先启用知识助手。", icon: "cube"),
            CoreMenuItems.Build("packet.trait.explain", 1, knowledge, "知识模块未加载，请先启用知识助手。", icon: "diag"),
            CoreMenuItems.Build("packet.analyze.ai", 2, ai, "需启用 AI 模块或开启离线分析。", icon: "pulse"),
            CoreMenuItems.Build("packet.note.add", 0, writable, "当前会话只读，无法写入备注。", icon: "plus"),
            CoreMenuItems.Build("packet.modify.draft", 1, rules, "改包通道不可用（规则模块未加载）。", icon: "sliders"),
            CoreMenuItems.Build("packet.filter.app", 0, hasApp, "该包没有应用归属。", label: hasApp && !string.IsNullOrWhiteSpace(CoreMenuItems.Attr(ctx, "appName")) ? $"按应用筛选（{CoreMenuItems.Attr(ctx, "appName")}）" : null, icon: "apps"),
            CoreMenuItems.Build("packet.filter.proto", 1, hasProtocol, "协议尚未识别。", label: hasProtocol ? $"按协议筛选（{CoreMenuItems.Attr(ctx, "protocolLabel") ?? CoreMenuItems.Attr(ctx, "protocol")}）" : null, icon: "sliders"),
            CoreMenuItems.Build("session.follow", 2, hasFlow, "该包不属于可定位的流。", icon: "pulse"),
            CoreMenuItems.Build("packet.copy.summary", 0, icon: "share"),
            CoreMenuItems.Build("packet.copy.hex", 1, hasPayload, "原始字节不可读。", icon: "cube"),
            CoreMenuItems.Build("packet.copy.text", 2, hasPayload, "原始字节不可读。", icon: "menu"),
            CoreMenuItems.Build("packet.copy.carray", 3, hasPayload, "原始字节不可读。", icon: "cube"),
            CoreMenuItems.Build("packet.copy.base64", 4, hasPayload, "原始字节不可读。", icon: "cube"),
            CoreMenuItems.Build("packet.copy.curl", 5, hasCurl, "仅解码成功的 HTTP 请求可用", icon: "share"),
            CoreMenuItems.Build("packet.export.selected", 0, persisted, "会话尚未持久化，无法导出。", icon: "share"),
        ];
        return ValueTask.FromResult(items);
    }
}

/// <summary>核心 provider：包载荷字节选区（PacketPayloadSelection，优先级 20）。</summary>
public sealed class PayloadSelectionContextMenuProvider : IContextMenuProvider
{
    /// <inheritdoc />
    public string Id => "core.payload-selection";

    /// <inheritdoc />
    public int Priority => 20;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ContextMenuItem>> ContributeAsync(ContextMenuContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();
        if (ctx.Target.Kind != ContextMenuTargetKind.PacketPayloadSelection
            || ctx.Target.Selection is not { Length: >= 1 } selection)
        {
            return ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>([]);
        }

        var writable = CoreMenuItems.IsNotFalse(ctx, "writable");
        var viewerOpen = CoreMenuItems.IsNotFalse(ctx, "viewerOpen");
        var knowledge = CoreMenuItems.HasModule(ctx, "knowledge");
        var rules = CoreMenuItems.HasModule(ctx, "rules");
        var findable = selection.Length is >= 1 and <= 64;

        IReadOnlyList<ContextMenuItem> items =
        [
            CoreMenuItems.Build("payload.binary.open", 0, icon: "cube"),
            CoreMenuItems.Build("payload.field.explain", 0, knowledge, "知识模块未加载，请先启用知识助手。", icon: "search"),
            CoreMenuItems.Build("payload.find.next", 1, findable, "选区长度需在 1–64 字节之间才能查找。", icon: "search"),
            CoreMenuItems.Build("viewer.find.open", 2, viewerOpen, "字节查看器尚未打开。", icon: "search"),
            CoreMenuItems.Build("payload.note.add", 0, writable, "当前会话只读，无法写入备注。", icon: "plus"),
            CoreMenuItems.Build("payload.modify.draft", 1, rules, "改包通道不可用（规则模块未加载）。", icon: "sliders"),
            CoreMenuItems.Build("payload.copy.hex", 0, icon: "cube"),
            CoreMenuItems.Build("payload.copy.hex.offsets", 1, icon: "cube"),
            CoreMenuItems.Build("payload.copy.text", 2, icon: "menu"),
            CoreMenuItems.Build("payload.copy.carray", 3, icon: "cube"),
            CoreMenuItems.Build("payload.copy.base64", 4, icon: "cube"),
        ];
        return ValueTask.FromResult(items);
    }
}

/// <summary>核心 provider：应用标签（AppChip，优先级 30）。</summary>
public sealed class AppContextMenuProvider : IContextMenuProvider
{
    /// <inheritdoc />
    public string Id => "core.app";

    /// <inheritdoc />
    public int Priority => 30;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ContextMenuItem>> ContributeAsync(ContextMenuContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();
        if (ctx.Target.Kind != ContextMenuTargetKind.AppChip)
        {
            return ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>([]);
        }

        var hasApp = !string.IsNullOrWhiteSpace(ctx.Target.AppId ?? ctx.AppName);
        var ai = CoreMenuItems.HasModule(ctx, "ai") || CoreMenuItems.IsTrue(ctx, "offlineAnalysis");

        IReadOnlyList<ContextMenuItem> items =
        [
            CoreMenuItems.Build("packet.filter.app", 0, hasApp, "该应用缺少标识，无法筛选。", label: hasApp && !string.IsNullOrWhiteSpace(ctx.AppName) ? $"按应用筛选：{ctx.AppName}" : null, icon: "apps"),
            CoreMenuItems.Build("packet.analyze.ai", 1, ai, "需启用 AI 模块或开启离线分析。", icon: "pulse"),
        ];
        return ValueTask.FromResult(items);
    }
}

/// <summary>核心 provider：会话 / 事务行（ExchangeRow，优先级 40）。</summary>
public sealed class ExchangeContextMenuProvider : IContextMenuProvider
{
    /// <inheritdoc />
    public string Id => "core.exchange";

    /// <inheritdoc />
    public int Priority => 40;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ContextMenuItem>> ContributeAsync(ContextMenuContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();
        if (ctx.Target.Kind != ContextMenuTargetKind.ExchangeRow)
        {
            return ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>([]);
        }

        var hasFlow = CoreMenuItems.IsTrue(ctx, "hasFlow");
        var persisted = CoreMenuItems.IsNotFalse(ctx, "persisted");

        IReadOnlyList<ContextMenuItem> items =
        [
            CoreMenuItems.Build("session.follow", 0, hasFlow, "该事务不属于可定位的流。", icon: "pulse"),
            CoreMenuItems.Build("packet.export.selected", 0, persisted, "会话尚未持久化，无法导出。", icon: "share"),
        ];
        return ValueTask.FromResult(items);
    }
}

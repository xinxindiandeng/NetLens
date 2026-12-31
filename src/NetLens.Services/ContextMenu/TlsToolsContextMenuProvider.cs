namespace NetLens.Services.ContextMenu;

using NetLens.Kernel.Menus;

/// <summary>
/// 插件菜单 provider：ACME TLS 工具（<c>acme.tls-tools</c>，优先级 100 走插件分区）：
/// 为包行追加「查看 TLS 证书链 / 导出证书 PEM」两项，非 TLS 会话按原型显示禁用原因。
/// </summary>
public sealed class TlsToolsContextMenuProvider : IContextMenuProvider
{
    /// <summary>插件 Id（菜单分组标题「插件 · acme.tls-tools（Plugin 分区）」）。</summary>
    public const string PluginId = "acme.tls-tools";

    /// <summary>查看 TLS 证书链命令 Id。</summary>
    public const string ChainCommandId = "acme.tls.chain";

    /// <summary>导出证书 PEM 命令 Id。</summary>
    public const string ExportPemCommandId = "acme.tls.export-pem";

    /// <inheritdoc />
    public string Id => PluginId;

    /// <inheritdoc />
    public int Priority => 100;

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<ContextMenuItem>> ContributeAsync(ContextMenuContext ctx, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ct.ThrowIfCancellationRequested();
        if (ctx.Target.Kind != ContextMenuTargetKind.PacketRow)
        {
            return ValueTask.FromResult<IReadOnlyList<ContextMenuItem>>([]);
        }

        var isTls = CoreMenuItems.IsTrue(ctx, "isTls");
        IReadOnlyList<ContextMenuItem> items =
        [
            new(
                ChainCommandId,
                "查看 TLS 证书链（ACME 插件）",
                ContextMenuSection.Plugin,
                0,
                IconKey: "cube",
                State: isTls ? ContextMenuItemState.Enabled : ContextMenuItemState.Disabled,
                DisabledReason: isTls ? null : "非 TLS 会话"),
            new(
                ExportPemCommandId,
                "导出证书 PEM（ACME 插件）",
                ContextMenuSection.Plugin,
                1,
                IconKey: "share",
                State: isTls ? ContextMenuItemState.Enabled : ContextMenuItemState.Disabled,
                DisabledReason: isTls ? null : "非 TLS 会话"),
        ];
        return ValueTask.FromResult(items);
    }
}

namespace NetLens.Services.ContextMenu;

using NetLens.Kernel.Menus;

/// <summary>上下文菜单命令目录条目（§24.1）：只描述命令元数据，不执行动作。</summary>
/// <param name="CommandId">命令 Id（稳定标识）。</param>
/// <param name="DefaultLabel">默认显示文案。</param>
/// <param name="Section">默认分组。</param>
/// <param name="DefaultShortcut">默认快捷键展示文本（可空）。</param>
/// <param name="Requirements">可用条件标签（能力 / 模块 / 权限 / 状态，供执行时二次校验）。</param>
/// <param name="IsDangerous">是否危险操作（执行前需二次确认）。</param>
/// <param name="ConfirmRequired">是否要求确认。</param>
public sealed record ContextMenuCommandInfo(
    string CommandId,
    string DefaultLabel,
    ContextMenuSection Section,
    string? DefaultShortcut = null,
    IReadOnlyList<string>? Requirements = null,
    bool IsDangerous = false,
    bool ConfirmRequired = false);

/// <summary>核心命令目录（§24.1 节选）：菜单项只能引用此处登记的命令 Id。</summary>
public static class ContextMenuCommandCatalog
{
    private static readonly ContextMenuCommandInfo[] Commands =
    [
        new("packet.open.detail", "查看详情", ContextMenuSection.Primary, "Enter", ["packet"]),
        new("packet.binary.open", "查看二进制与文本…", ContextMenuSection.Primary, "Ctrl+Shift+B", ["packet", "payload"]),
        new("packet.bookmark.toggle", "添加/移除书签", ContextMenuSection.Primary, "Ctrl+D", ["packet", "storage"]),
        new("packet.copy.summary", "复制包摘要", ContextMenuSection.Copy, "Ctrl+C", ["packet"]),
        new("packet.copy.hex", "复制字节（Hex）", ContextMenuSection.Copy, "Ctrl+Shift+H", ["packet", "payload"]),
        new("packet.copy.text", "复制文本（ASCII/UTF-8）", ContextMenuSection.Copy, null, ["packet", "payload"]),
        new("packet.copy.carray", "复制为 C 数组", ContextMenuSection.Copy, null, ["packet", "payload"]),
        new("packet.copy.base64", "复制为 Base64", ContextMenuSection.Copy, null, ["packet", "payload"]),
        new("packet.copy.curl", "复制为 curl", ContextMenuSection.Copy, null, ["packet", "http"]),
        new("packet.note.add", "添加备注…", ContextMenuSection.Modify, "F2", ["packet", "storage"]),
        new("packet.knowledge.query", "在知识助手中查询", ContextMenuSection.Inspect, null, ["packet", "knowledge"]),
        new("packet.trait.explain", "解读包特性", ContextMenuSection.Inspect, null, ["packet", "knowledge"]),
        new("packet.analyze.ai", "AI 协助分析", ContextMenuSection.Inspect, null, ["packet", "analysis"]),
        new("packet.modify.draft", "基于此包生成改包草案…", ContextMenuSection.Modify, null, ["packet", "rules"]),
        new("packet.filter.app", "按应用筛选", ContextMenuSection.Filter, null, ["packet", "app"]),
        new("packet.filter.proto", "按协议筛选", ContextMenuSection.Filter, null, ["packet", "protocol"]),
        new("session.follow", "追踪所属流", ContextMenuSection.Filter, "Ctrl+Shift+F", ["packet", "flow"]),
        new("packet.export.selected", "导出所选包…", ContextMenuSection.Export, null, ["packet", "storage"]),
        new("payload.binary.open", "在字节查看器中查看选区…", ContextMenuSection.Primary, null, ["packet", "selection"]),
        new("payload.copy.hex", "复制选中 Hex（不带偏移）", ContextMenuSection.Copy, "Ctrl+C", ["packet", "selection"]),
        new("payload.copy.hex.offsets", "复制选中 Hex（带偏移）", ContextMenuSection.Copy, null, ["packet", "selection"]),
        new("payload.copy.text", "复制选中文本", ContextMenuSection.Copy, null, ["packet", "selection"]),
        new("payload.copy.carray", "复制为 C 数组", ContextMenuSection.Copy, null, ["packet", "selection"]),
        new("payload.copy.base64", "复制为 Base64", ContextMenuSection.Copy, null, ["packet", "selection"]),
        new("payload.field.explain", "这段字节是什么？（字段帮助）", ContextMenuSection.Inspect, "F1", ["packet", "selection", "knowledge"]),
        new("payload.note.add", "为选区添加备注…", ContextMenuSection.Modify, null, ["packet", "selection", "storage"]),
        new("payload.modify.draft", "用此选区生成改包草案…", ContextMenuSection.Modify, null, ["packet", "selection", "rules"]),
        new("payload.find.next", "查找下一处相同字节", ContextMenuSection.Inspect, "F3", ["packet", "selection"]),
        new("viewer.find.open", "在字节查看器中查找…", ContextMenuSection.Inspect, "Ctrl+F", ["binaryViewer"]),
        new("viewer.find.next", "下一处命中", ContextMenuSection.Inspect, "F3", ["binaryViewer"]),
        new("viewer.find.prev", "上一处命中", ContextMenuSection.Inspect, "Shift+F3", ["binaryViewer"]),
    ];

    /// <summary>全部核心命令（按登记顺序）。</summary>
    public static IReadOnlyList<ContextMenuCommandInfo> All => Commands;

    /// <summary>按命令 Id 查目录（不区分大小写）。</summary>
    /// <param name="commandId">命令 Id。</param>
    /// <param name="info">取到的目录条目。</param>
    public static bool TryGet(string? commandId, out ContextMenuCommandInfo info)
    {
        if (!string.IsNullOrWhiteSpace(commandId))
        {
            var trimmed = commandId.Trim();
            foreach (var command in Commands)
            {
                if (string.Equals(command.CommandId, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    info = command;
                    return true;
                }
            }
        }

        info = null!;
        return false;
    }
}

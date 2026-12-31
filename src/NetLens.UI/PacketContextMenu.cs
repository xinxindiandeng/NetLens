namespace NetLens.UI;

using System.Text;
using Avalonia.Controls;
using NetLens.Application.UseCases;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Menus;
using NetLens.UI.Services;

/// <summary>包行右键菜单的纯数据（行上的事实，不含控件引用）。</summary>
/// <param name="PacketId">包 ID。</param>
/// <param name="Sequence">包序号。</param>
/// <param name="Flow">五元组 / 流文本（可空）。</param>
/// <param name="App">应用名（可空）。</param>
/// <param name="Protocol">协议关键字（用于按协议筛选，可空）。</param>
/// <param name="Summary">复制的包摘要文本。</param>
internal sealed record PacketMenuData(
    long PacketId,
    long Sequence,
    string? Flow,
    string? App,
    string? Protocol,
    string Summary);

/// <summary>
/// 包行右键菜单的页面能力挂载点：为 <c>null</c> 的成员表示该能力在本页不可用，
/// 对应菜单项不会出现（不呈现做不到的项，避免点了没反应）。
/// </summary>
internal sealed class PacketMenuHooks
{
    /// <summary>读取包原始字节（复制 Hex / 文本 / C 数组 / Base64 用）。</summary>
    public Func<long, Task<byte[]?>>? LoadBytes { get; init; }

    /// <summary>查看详情（定位到详情坞 / 详情栏）。</summary>
    public Action? OpenDetail { get; init; }

    /// <summary>查看二进制与文本（详情坞切字节视图）。</summary>
    public Action? OpenBinary { get; init; }

    /// <summary>追踪所属流。</summary>
    public Action? Follow { get; init; }

    /// <summary>基于此包生成改包草案。</summary>
    public Action? Modify { get; init; }

    /// <summary>为包添加备注（页面负责弹编辑器）。</summary>
    public Action? AddNote { get; init; }

    /// <summary>按协议筛选（参数为协议关键字）。</summary>
    public Action<string>? FilterProtocol { get; init; }

    /// <summary>导出此包载荷。</summary>
    public Func<Task>? Export { get; init; }
}

/// <summary>
/// 包行右键菜单（§24.2）：把 <see cref="ShowContextMenuUseCase"/> 构建的分组模型渲染成菜单并分发命令。
/// 菜单文案、分组、排序、快捷键与禁用原因全部来自内核模型；本类只做「本页有无该能力」的裁剪与命令落地。
/// </summary>
internal sealed class PacketContextMenu(
    ShowContextMenuUseCase menus,
    MainWindow host,
    INotificationService notifications)
{
    private const string UnsupportedCode = LogEvents.UiInteractionDegraded;

    /// <summary>弹出菜单并在选择后执行（关闭未选时不动作）。</summary>
    /// <param name="anchor">锚点控件（菜单在鼠标位置展开）。</param>
    /// <param name="data">包行数据。</param>
    /// <param name="hooks">页面能力挂载点。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task ShowAsync(Control anchor, PacketMenuData data, PacketMenuHooks hooks, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(hooks);

        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["hasPayload"] = hooks.LoadBytes is null ? "false" : "true",
            ["writable"] = hooks.AddNote is null ? "false" : "true",
            ["persisted"] = "true",
            ["hasFlow"] = string.IsNullOrWhiteSpace(data.Flow) ? "false" : "true",
            ["protocol"] = data.Protocol ?? string.Empty,
        };
        if (!string.IsNullOrWhiteSpace(data.App))
        {
            attributes["app"] = data.App;
            attributes["appName"] = data.App;
        }

        var target = new ContextMenuTarget(ContextMenuTargetKind.PacketRow, PacketId: data.PacketId, AppId: data.App, Attributes: attributes);
        var result = await menus.ExecuteAsync(new ShowContextMenuCommand(target), ct).ConfigureAwait(true);
        if (!result.IsSuccess || result.Value is not { } model)
        {
            notifications.Show(UiNotificationLevel.Warning, UnsupportedCode, "右键菜单不可用：" + (result.Error?.Message ?? "未返回菜单模型"));
            return;
        }

        var items = model.Items.Where(item => IsSupported(item.CommandId, hooks)).ToList();
        if (items.Count == 0)
        {
            return;
        }

        var commandId = await ContextMenuView.ShowAsync(anchor, items).ConfigureAwait(true);
        if (commandId is null)
        {
            return;
        }

        await ExecuteAsync(commandId, data, hooks).ConfigureAwait(true);
    }

    /// <summary>
    /// 本页能落地的命令集合：书签（无写入通道）、知识 / AI（无面板入口）、curl（需请求报文）、
    /// 按应用筛选（过滤表达式无应用维度）暂不呈现。
    /// </summary>
    internal static bool IsSupported(string commandId, PacketMenuHooks hooks) => commandId switch
    {
        "packet.open.detail" => hooks.OpenDetail is not null,
        "packet.binary.open" => hooks.OpenBinary is not null,
        "packet.bookmark.toggle" => false,
        "packet.copy.summary" => true,
        "packet.copy.hex" or "packet.copy.text" or "packet.copy.carray" or "packet.copy.base64" => hooks.LoadBytes is not null,
        "packet.copy.curl" => false,
        "packet.note.add" => hooks.AddNote is not null,
        "packet.knowledge.query" or "packet.trait.explain" or "packet.analyze.ai" => false,
        "packet.modify.draft" => hooks.Modify is not null,
        "packet.filter.app" => false,
        "packet.filter.proto" => hooks.FilterProtocol is not null,
        "session.follow" => hooks.Follow is not null,
        "packet.export.selected" => hooks.Export is not null,
        _ => false,
    };

    private async Task ExecuteAsync(string commandId, PacketMenuData data, PacketMenuHooks hooks)
    {
        switch (commandId)
        {
            case "packet.open.detail":
                hooks.OpenDetail?.Invoke();
                break;
            case "packet.binary.open":
                hooks.OpenBinary?.Invoke();
                break;
            case "packet.copy.summary":
                await host.CopyAsync(data.Summary).ConfigureAwait(true);
                break;
            case "packet.copy.hex":
                await CopyBytesAsync(data, hooks, static bytes => HexFormat.ToHex(bytes, upperCase: true)).ConfigureAwait(true);
                break;
            case "packet.copy.text":
                await CopyBytesAsync(data, hooks, static bytes => Encoding.UTF8.GetString(bytes)).ConfigureAwait(true);
                break;
            case "packet.copy.carray":
                await CopyBytesAsync(data, hooks, static bytes => HexFormat.ToCArray(bytes)).ConfigureAwait(true);
                break;
            case "packet.copy.base64":
                await CopyBytesAsync(data, hooks, static bytes => Convert.ToBase64String(bytes)).ConfigureAwait(true);
                break;
            case "packet.note.add":
                hooks.AddNote?.Invoke();
                break;
            case "packet.modify.draft":
                hooks.Modify?.Invoke();
                break;
            case "packet.filter.proto":
                if (!string.IsNullOrWhiteSpace(data.Protocol))
                {
                    hooks.FilterProtocol?.Invoke(data.Protocol);
                }

                break;
            case "session.follow":
                hooks.Follow?.Invoke();
                break;
            case "packet.export.selected":
                if (hooks.Export is { } export)
                {
                    await export().ConfigureAwait(true);
                }

                break;
        }
    }

    private async Task CopyBytesAsync(
        PacketMenuData data,
        PacketMenuHooks hooks,
        Func<byte[], string> format)
    {
        if (hooks.LoadBytes is null)
        {
            return;
        }

        var bytes = await hooks.LoadBytes(data.PacketId).ConfigureAwait(true);
        if (bytes is not { Length: > 0 })
        {
            notifications.Show(UiNotificationLevel.Warning, UnsupportedCode, "该包原始字节不可读（仅元数据）。");
            return;
        }

        await host.CopyAsync(format(bytes)).ConfigureAwait(true);
    }
}

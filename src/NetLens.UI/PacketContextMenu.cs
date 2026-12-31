namespace NetLens.UI;

using System.Text;
using Avalonia.Controls;
using NetLens.Application.UseCases;
using NetLens.Kernel.Binary;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Menus;
using NetLens.Services.Tls;
using NetLens.UI.Services;

/// <summary>包行右键菜单的纯数据（行上的事实，不含控件引用）。</summary>
/// <param name="PacketId">包 ID。</param>
/// <param name="Sequence">包序号。</param>
/// <param name="Flow">五元组 / 流文本（可空）。</param>
/// <param name="App">应用名（可空）。</param>
/// <param name="Protocol">协议关键字（过滤 DSL 记号，可空；如 <c>http1</c> / <c>tls</c>）。</param>
/// <param name="Summary">复制的包摘要文本。</param>
/// <param name="ProtocolLabel">协议显示名（可空；用于菜单文案「按协议筛选（HTTP/1.1）」，缺省回落到关键字）。</param>
/// <param name="IsBookmarked">该包当前是否已加书签（菜单据此显示「添加书签 / 移除书签」与勾选态）。</param>
internal sealed record PacketMenuData(
    long PacketId,
    long Sequence,
    string? Flow,
    string? App,
    string? Protocol,
    string Summary,
    string? ProtocolLabel = null,
    bool IsBookmarked = false);

/// <summary>
/// 包行右键菜单的页面能力挂载点：为 <c>null</c> 的成员表示该能力在本页不可用，
/// 菜单项仍按原型呈现，但置灰并在右侧给出禁用原因（不再裁剪掉整行）。
/// </summary>
internal sealed class PacketMenuHooks
{
    /// <summary>读取包原始字节（复制 Hex / 文本 / C 数组 / Base64 用）。</summary>
    public Func<long, Task<byte[]?>>? LoadBytes { get; init; }

    /// <summary>查看详情（定位到详情窗口 / 详情栏）。</summary>
    public Action? OpenDetail { get; init; }

    /// <summary>查看二进制与文本（打开二进制查看器）。</summary>
    public Action? OpenBinary { get; init; }

    /// <summary>切换书签（可空：当前页面未接入书签时置灰）；返回切换后的状态（<c>true</c>=已收藏），失败返回 <c>null</c>。</summary>
    public Func<Task<bool?>>? ToggleBookmark { get; init; }

    /// <summary>读取并生成 curl 命令（非 HTTP 或解码失败返回 <c>null</c>）。</summary>
    public Func<long, Task<string?>>? LoadCurl { get; init; }

    /// <summary>追踪所属流。</summary>
    public Action? Follow { get; init; }

    /// <summary>基于此包生成改包草案。</summary>
    public Action? Modify { get; init; }

    /// <summary>为包添加备注（页面负责打开备注编辑器）。</summary>
    public Action? AddNote { get; init; }

    /// <summary>按应用筛选（参数为应用名）。</summary>
    public Action<string>? FilterApp { get; init; }

    /// <summary>按协议筛选（参数为协议关键字）。</summary>
    public Action<string>? FilterProtocol { get; init; }

    /// <summary>导出此包载荷。</summary>
    public Func<Task>? Export { get; init; }
}

/// <summary>
/// 包行右键菜单（§24.1 / §24.2）：把 <see cref="ShowContextMenuUseCase"/> 构建的分组模型渲染成原型 <c>.ctx-menu</c> 菜单并分发命令。
/// 菜单文案、图标、分组顺序、快捷键与禁用原因全部来自内核模型；本类只做「本页有无该能力」的禁用态降级与命令落地。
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

        var isHttp = data.Protocol is "http1" or "http2" or "http3" or "http" or "websocket";
        var isTls = data.Protocol is "tls" or "dtls";
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["hasPayload"] = hooks.LoadBytes is null ? "false" : "true",
            ["writable"] = "true",
            ["persisted"] = "true",
            ["hasFlow"] = string.IsNullOrWhiteSpace(data.Flow) ? "false" : "true",
            ["hasCurl"] = hooks.LoadCurl is not null && isHttp ? "true" : "false",
            ["isTls"] = isTls ? "true" : "false",
            ["bookmarked"] = data.IsBookmarked ? "true" : "false",
            ["protocol"] = data.Protocol ?? string.Empty,
        };
        if (!string.IsNullOrWhiteSpace(data.ProtocolLabel))
        {
            attributes["protocolLabel"] = data.ProtocolLabel;
        }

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

        // 不裁剪：模型里每一项都按原型呈现；本页没有落点的项降级为禁用态（带右侧原因）
        var items = model.Items.Select(item => WithPageCapability(item, hooks)).ToList();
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

    /// <summary>把模型项按页面能力降级：模型可用但本页没有落点时改为禁用并写明原因。</summary>
    /// <param name="item">模型项。</param>
    /// <param name="hooks">页面能力挂载点。</param>
    internal static ContextMenuItem WithPageCapability(ContextMenuItem item, PacketMenuHooks hooks)
    {
        if (item.State is ContextMenuItemState.Disabled or ContextMenuItemState.CheckedDisabled or ContextMenuItemState.Hidden)
        {
            return item;
        }

        return IsSupported(item.CommandId, hooks)
            ? item
            : item with
            {
                State = ContextMenuItemState.Disabled,
                DisabledReason = PageUnavailableReason(item.CommandId),
            };
    }

    /// <summary>本页没有该能力时的禁用原因（展示在菜单项右侧）。</summary>
    /// <param name="commandId">命令 Id。</param>
    internal static string PageUnavailableReason(string commandId) => commandId switch
    {
        "packet.open.detail" => "当前页面没有详情视图",
        "packet.binary.open" => "当前页面没有字节视图",
        "packet.bookmark.toggle" => "书签功能尚未接入",
        "acme.tls.chain" or "acme.tls.export-pem" => "当前页面不能读取原始字节",
        "packet.copy.hex" or "packet.copy.text" or "packet.copy.carray" or "packet.copy.base64" => "当前页面不能读取原始字节",
        "packet.copy.curl" => "当前页面不能读取原始字节",
        "packet.note.add" => "当前页面不能写入备注",
        "packet.knowledge.query" or "packet.trait.explain" => "知识模块未加载，请先启用知识助手。",
        "packet.analyze.ai" => "需启用 AI 模块或开启离线分析。",
        "packet.modify.draft" => "当前页面没有改包入口",
        "packet.filter.app" => "过滤表达式不支持应用维度",
        "packet.filter.proto" => "当前页面不支持按协议筛选",
        "session.follow" => "当前页面不能定位所属流",
        "packet.export.selected" => "当前页面不支持导出",
        _ => "当前页面不可用",
    };

    /// <summary>
    /// 本页能落地的命令集合：详情 / 字节视图 / 书签 / 复制 / curl / 备注 / 改包 / 筛选 / 追踪 / 导出；
    /// 知识助手与 AI 分析暂无面板入口，TLS 插件命令按插件通道处理（未安装时提示）。
    /// </summary>
    /// <param name="commandId">命令 Id。</param>
    /// <param name="hooks">页面能力挂载点。</param>
    internal static bool IsSupported(string commandId, PacketMenuHooks hooks) => commandId switch
    {
        "packet.open.detail" => hooks.OpenDetail is not null,
        "packet.binary.open" => hooks.OpenBinary is not null,
        "packet.bookmark.toggle" => hooks.ToggleBookmark is not null,
        "packet.copy.summary" => true,
        "packet.copy.hex" or "packet.copy.text" or "packet.copy.carray" or "packet.copy.base64" => hooks.LoadBytes is not null,
        "packet.copy.curl" => hooks.LoadCurl is not null,
        "packet.note.add" => hooks.AddNote is not null,
        "packet.knowledge.query" or "packet.trait.explain" or "packet.analyze.ai" => false,
        "packet.modify.draft" => hooks.Modify is not null,
        "packet.filter.app" => hooks.FilterApp is not null,
        "packet.filter.proto" => hooks.FilterProtocol is not null,
        "session.follow" => hooks.Follow is not null,
        "packet.export.selected" => hooks.Export is not null,
        "acme.tls.chain" or "acme.tls.export-pem" => hooks.LoadBytes is not null,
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
            case "packet.bookmark.toggle":
                if (hooks.ToggleBookmark is { } toggle && await toggle().ConfigureAwait(true) is { } bookmarked)
                {
                    notifications.Show(UiNotificationLevel.Success, LogEvents.PacketBookmarkToggled, bookmarked ? "已添加书签" : "已移除书签");
                }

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
            case "packet.copy.curl":
                if (hooks.LoadCurl is { } loadCurl)
                {
                    var curl = await loadCurl(data.PacketId).ConfigureAwait(true);
                    if (string.IsNullOrWhiteSpace(curl))
                    {
                        notifications.Show(UiNotificationLevel.Warning, UnsupportedCode, "无法从该包生成 curl：仅解码成功的 HTTP 请求可用。");
                    }
                    else
                    {
                        await host.CopyAsync(curl).ConfigureAwait(true);
                    }
                }

                break;
            case "packet.note.add":
                hooks.AddNote?.Invoke();
                break;
            case "packet.modify.draft":
                hooks.Modify?.Invoke();
                break;
            case "packet.filter.app":
                if (!string.IsNullOrWhiteSpace(data.App))
                {
                    hooks.FilterApp?.Invoke(data.App);
                }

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
            case "acme.tls.chain":
                if (await LoadTlsChainAsync(data, hooks).ConfigureAwait(true) is { } chain)
                {
                    TlsCertificateChainWindow.Show(host, chain);
                }

                break;
            case "acme.tls.export-pem":
                if (await LoadTlsChainAsync(data, hooks).ConfigureAwait(true) is { } exportChain)
                {
                    await ExportTlsPemAsync(exportChain).ConfigureAwait(true);
                }

                break;
        }
    }

    /// <summary>读取包原始字节并解析 TLS Certificate 握手得到证书链；不可读或无证书时提示并返回 <c>null</c>。</summary>
    private async Task<List<TlsCertificateInfo>?> LoadTlsChainAsync(PacketMenuData data, PacketMenuHooks hooks)
    {
        if (hooks.LoadBytes is null)
        {
            notifications.Show(UiNotificationLevel.Warning, UnsupportedCode, "当前页面不能读取原始字节，无法解析 TLS 证书链。");
            return null;
        }

        var bytes = await hooks.LoadBytes(data.PacketId).ConfigureAwait(true);
        if (bytes is not { Length: > 0 })
        {
            notifications.Show(UiNotificationLevel.Warning, UnsupportedCode, "该包原始字节不可读（仅元数据）。");
            return null;
        }

        var chain = TlsCertificateChain.Parse(bytes);
        if (chain.Count == 0)
        {
            notifications.Show(
                UiNotificationLevel.Info,
                LogEvents.TlsCertificateChain,
                "该包不包含可解析的 TLS Certificate 握手（TLS 1.3 证书位于加密握手，或该包不是证书包）。");
            return null;
        }

        return chain;
    }

    /// <summary>把证书链导出为 PEM 文件（弹保存框；取消不写盘）。</summary>
    private async Task ExportTlsPemAsync(List<TlsCertificateInfo> chain)
    {
        var pem = TlsCertificateChain.ToPem(chain);
        var path = await host.SaveTextFileAsync("导出证书 PEM（.pem）", [".pem"], pem).ConfigureAwait(true);
        if (path is null)
        {
            return;
        }

        notifications.Show(UiNotificationLevel.Success, LogEvents.TlsCertificateChain, $"已导出 {chain.Count} 张证书的 PEM：{path}");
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

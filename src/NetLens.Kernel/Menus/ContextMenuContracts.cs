namespace NetLens.Kernel.Menus;

/// <summary>菜单项贡献扩展点（§3.9 / §24.1）：实现必须纯函数、无 IO，所需数据由上下文带入。</summary>
public interface IContextMenuProvider
{
    /// <summary>贡献者 Id（核心 provider 为内置名，插件为插件 Id）。</summary>
    string Id { get; }

    /// <summary>优先级（核心 0–99，插件 100+）。</summary>
    int Priority { get; }

    /// <summary>贡献菜单项（纯函数，无 IO）。</summary>
    /// <param name="ctx">菜单上下文。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<IReadOnlyList<ContextMenuItem>> ContributeAsync(ContextMenuContext ctx, CancellationToken ct);
}

/// <summary>菜单上下文（provider 输入）。</summary>
/// <param name="Target">目标。</param>
/// <param name="Trigger">触发方式。</param>
/// <param name="LoadedModules">已加载模块 Id 集合。</param>
/// <param name="AppName">应用名（可空）。</param>
/// <param name="Protocol">协议名（可空）。</param>
/// <param name="IsHttpExchange">是否 HTTP 事务。</param>
/// <param name="DynamicPlugins">当前宿主是否支持动态插件。</param>
public sealed record ContextMenuContext(
    ContextMenuTarget Target,
    ContextMenuTrigger Trigger,
    IReadOnlySet<string> LoadedModules,
    string? AppName = null,
    string? Protocol = null,
    bool IsHttpExchange = false,
    bool DynamicPlugins = true);

/// <summary>平台渲染契约（UI 实现）：本层只定义契约，不引用 UI 类型。</summary>
public interface IContextMenuRenderer
{
    /// <summary>该平台默认触发方式。</summary>
    ContextMenuTrigger DefaultTrigger { get; }

    /// <summary>弹出菜单并等待选择；返回选中 <c>CommandId</c> 或 <c>null</c>（关闭未选）。</summary>
    /// <param name="model">菜单模型。</param>
    /// <param name="anchor">弹层锚点。</param>
    /// <param name="ct">取消令牌。</param>
    Task<string?> ShowAsync(ContextMenuModel model, UiAnchor anchor, CancellationToken ct);

    /// <summary>关闭当前菜单。</summary>
    Task CloseAsync();
}

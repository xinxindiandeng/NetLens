namespace NetLens.UI.Services;

using NetLens.Kernel.Primitives;
using NetLens.Kernel.Workspaces;

// UI 服务契约（UI 规范 §30.3，手写实现 ADR-0001）：本文件不引用 Avalonia，
// 视图模型（含移动端复用）只依赖这里的接口；具体实现见 UiServices.cs。

/// <summary>外观（系统 / 亮 / 暗）。</summary>
public enum UiAppearance
{
    /// <summary>跟随系统。</summary>
    System,

    /// <summary>亮色。</summary>
    Light,

    /// <summary>暗色。</summary>
    Dark,
}

/// <summary>动效等级（映射系统"减少动态效果"与低端降级）。</summary>
public enum UiMotionLevel
{
    /// <summary>完整动效。</summary>
    Full,

    /// <summary>减弱动效。</summary>
    Reduced,

    /// <summary>关闭动效。</summary>
    Off,
}

/// <summary>通知级别。</summary>
public enum UiNotificationLevel
{
    /// <summary>信息。</summary>
    Info,

    /// <summary>成功。</summary>
    Success,

    /// <summary>警告。</summary>
    Warning,

    /// <summary>错误。</summary>
    Error,
}

/// <summary>一条通知（码 + 文案 + 时间；面向用户只显示码与本地化文案）。</summary>
public sealed record UiNotification(UiNotificationLevel Level, string Code, string Message, DateTimeOffset At);

/// <summary>
/// 面板描述（§26.3 工作台面板注册）：在 UI 层分区（<see cref="Region"/>）与显隐之上携带 Kernel
/// <see cref="WorkspacePanelDescriptor"/> 的分组 / 顺序 / 模块 / 能力门控字段。
/// </summary>
public sealed record UiPanelDescriptor(
    string Id,
    string Title,
    string Region,
    bool Visible = true,
    WorkspacePanelGroup Group = WorkspacePanelGroup.Inspect,
    int Order = 0,
    string IconKey = "",
    string? ModuleId = null,
    string? RequiredCapability = null,
    WorkspacePanelPlacement Placement = WorkspacePanelPlacement.Dock,
    bool MobileAvailable = true,
    bool Closeable = true,
    int DefaultWidth = 320,
    bool NeedsSelection = false)
{
    /// <summary>转为 Kernel 面板描述符（布局状态与能力门控使用）。</summary>
    public WorkspacePanelDescriptor ToKernel() =>
        new(Id, Title, IconKey, Order, Group, ModuleId, RequiredCapability, Placement, MobileAvailable, Closeable, DefaultWidth)
        {
            NeedsSelection = NeedsSelection,
        };
}

/// <summary>快捷键绑定（手势 + 命令 + 作用域）。</summary>
public sealed record UiShortcutBinding(string Gesture, string Command, string Scope = "全局");

/// <summary>快捷键冲突（同一手势被多个命令占用）。</summary>
public sealed record UiShortcutConflict(string Gesture, IReadOnlyList<string> Commands);

/// <summary>文件选择参数（扩展名可写 <c>.pcap</c> 或 <c>*.pcap</c>）。</summary>
public sealed record UiFilePickerOptions(string Title, IReadOnlyList<string>? Extensions = null, bool AllowMultiple = false);

/// <summary>浮层菜单项。</summary>
public sealed record UiOverlayItem(string Text, Action Invoke);

/// <summary>UI 线程调度（唯一允许跨线程回界面的入口）。</summary>
public interface IUiDispatcher
{
    /// <summary>当前是否在 UI 线程。</summary>
    bool CheckAccess();

    /// <summary>投递到 UI 线程（不等待）。</summary>
    void Post(Action action);

    /// <summary>切到 UI 线程执行并等待完成。</summary>
    Task InvokeAsync(Func<Task> action);
}

/// <summary>页面导航（路由即 <see cref="ShellPage"/>，带返回栈）。</summary>
public interface INavigationService
{
    /// <summary>当前页面。</summary>
    ShellPage Current { get; }

    /// <summary>导航完成（参数为目标页面）。</summary>
    event EventHandler<ShellPage>? Navigated;

    /// <summary>导航到指定页面；已在该页返回 <c>false</c>。</summary>
    bool Navigate(ShellPage page);

    /// <summary>返回上一页；无历史返回 <c>false</c>。</summary>
    bool GoBack();
}

/// <summary>模态确认 / 提示（页面不自己弹窗）。</summary>
public interface IDialogService
{
    /// <summary>确认框；<c>true</c> 表示用户确认。</summary>
    Task<bool> ConfirmAsync(string title, string message, string confirmText = "确定", string cancelText = "取消");

    /// <summary>提示框（只有一个关闭按钮）。</summary>
    Task AlertAsync(string title, string message, string closeText = "关闭");
}

/// <summary>通知中心（去重 + 上限，历史可查）。</summary>
public interface INotificationService
{
    /// <summary>最近通知（最多 100 条，旧的先丢）。</summary>
    IReadOnlyList<UiNotification> History { get; }

    /// <summary>新通知（已在 UI 线程）。</summary>
    event EventHandler<UiNotification>? Notified;

    /// <summary>显示通知（同码同文案自动去重）。</summary>
    void Show(UiNotificationLevel level, string code, string message);

    /// <summary>按码清除通知。</summary>
    void Dismiss(string code);
}

/// <summary>全局忙碌状态（可嵌套；是否 >500 ms 才显示由视图决定）。</summary>
public interface IShellBusyService
{
    /// <summary>是否有未结束的忙碌区间。</summary>
    bool IsBusy { get; }

    /// <summary>当前标题。</summary>
    string Title { get; }

    /// <summary>当前进度（0–100）。</summary>
    int Percent { get; }

    /// <summary>状态变化。</summary>
    event EventHandler? Changed;

    /// <summary>进入忙碌区间；<see cref="IDisposable.Dispose"/> 退出。</summary>
    IDisposable Begin(string title);

    /// <summary>上报进度。</summary>
    void Report(int percent);
}

/// <summary>外观与动效（只经主题/令牌应用，不改控件硬编码颜色）。</summary>
public interface IThemeService
{
    /// <summary>当前外观。</summary>
    UiAppearance Appearance { get; }

    /// <summary>当前动效等级。</summary>
    UiMotionLevel Motion { get; }

    /// <summary>应用外观与动效；失败回退系统外观，不重建窗口。</summary>
    Task ApplyAsync(UiAppearance appearance, UiMotionLevel motion);
}

/// <summary>面板注册与显隐（显隐与坞宽由 Kernel <see cref="WorkspaceLayoutService"/> 持久化，§26.3）。</summary>
public interface IPanelService
{
    /// <summary>已注册面板。</summary>
    IReadOnlyList<UiPanelDescriptor> Panels { get; }

    /// <summary>面板集合、显隐或布局变化。</summary>
    event EventHandler? Changed;

    /// <summary>注册（同 Id 覆盖；显隐按布局记忆恢复）。</summary>
    void Register(UiPanelDescriptor panel);

    /// <summary>设置显隐；未注册或状态未变返回 <c>false</c>。</summary>
    bool SetVisible(string id, bool visible);

    /// <summary>详情坞宽度（px）：读写 Kernel 布局状态（夹取 200–720）。</summary>
    double DockWidth { get; set; }

    /// <summary>Kernel 布局服务（显隐 / 坞宽 / 激活面板 / 折叠分组，单一事实源）。</summary>
    WorkspaceLayoutService Layout { get; }
}

/// <summary>剪贴板（复制失败不静默：返回 <c>false</c> 由调用方提示）。</summary>
public interface IClipboardService
{
    /// <summary>写入文本；无宿主或剪贴板不可用返回 <c>false</c>。</summary>
    Task<bool> SetTextAsync(string text);
}

/// <summary>文件选择（返回规范化本地路径；取消返回空）。</summary>
public interface IFilePickerService
{
    /// <summary>打开文件。</summary>
    Task<IReadOnlyList<string>> PickOpenAsync(UiFilePickerOptions options);

    /// <summary>保存文件；取消返回 <c>null</c>。</summary>
    Task<string?> PickSaveAsync(UiFilePickerOptions options);
}

/// <summary>快捷键注册与冲突检测。</summary>
public interface IShortcutService
{
    /// <summary>已注册绑定。</summary>
    IReadOnlyList<UiShortcutBinding> Bindings { get; }

    /// <summary>注册绑定。</summary>
    void Register(UiShortcutBinding binding);

    /// <summary>检测冲突（同一手势多个命令）。</summary>
    IReadOnlyList<UiShortcutConflict> Validate();

    /// <summary>清空注册表（改键后重新登记，避免旧手势残留导致假冲突）。</summary>
    void Reset();
}

/// <summary>本地化（缺键回退为键名，便于发现漏翻译）。</summary>
public interface ILocalizationService
{
    /// <summary>当前 culture（<c>zh-Hans</c> / <c>en</c>）。</summary>
    string Culture { get; }

    /// <summary>取文案。</summary>
    string this[string key] { get; }

    /// <summary>切换 culture（未知 culture 保持当前）。</summary>
    Task SwitchAsync(string culture);
}

/// <summary>浮层宿主（右键菜单 / 抽屉内容的挂载点）。</summary>
public interface IOverlayService
{
    /// <summary>是否有打开的浮层。</summary>
    bool IsOpen { get; }

    /// <summary>显示浮层内容；无宿主持有非控件内容返回 <c>false</c>。</summary>
    bool Show(object content);

    /// <summary>关闭全部浮层。</summary>
    void CloseAll();
}

/// <summary>统一错误呈现（码 + 文案；异常对象只进日志与详情）。</summary>
public interface IUiErrorPresenter
{
    /// <summary>呈现可预期失败。</summary>
    void Present(ErrorInfo error);

    /// <summary>呈现未处理异常（码 <c>UI-3001</c>）。</summary>
    void PresentFatal(Exception exception);
}

/// <summary>应用选择器对话框（§21.7.1，v3.117 增补）：视图模型请求弹出系统进程选择器，由视图层实现模态窗口。</summary>
public interface IAppPickerDialogService
{
    /// <summary>打开选择器；取消或宿主未接入返回 <c>null</c>，确认返回生成的选择。</summary>
    /// <param name="ct">取消令牌。</param>
    Task<NetLens.Kernel.Models.AppCaptureSelection?> PickAsync(CancellationToken ct = default);
}

/// <summary>独立窗口启动（v3.117 增补）：追踪流窗口与改包 / 封包对话框由视图层创建，视图模型只发命令。</summary>
public interface IShellWindowService
{
    /// <summary>按会话打开追踪流窗口。</summary>
    /// <param name="sessionId">会话 ID。</param>
    void OpenFollow(long sessionId);

    /// <summary>打开改包 / 封包 / 回抓验证对话框（改包服务未接入时提示不静默）。</summary>
    /// <param name="packetId">源包 ID。</param>
    /// <param name="sequence">源包序号。</param>
    /// <param name="sessionId">源包所属会话 ID（可空）。</param>
    /// <param name="flow">五元组文本（可空）。</param>
    void OpenModify(long packetId, long sequence, long? sessionId, string? flow);
}

/// <summary>命令面板最近使用记录（§29.15，v3.117 增补）：读写最近执行过的命令 id（最多 5 条，跨重启保留）。</summary>
public interface ICommandRecentStore
{
    /// <summary>读取最近使用（最近执行的排最前；缺失或损坏返回空表）。</summary>
    IReadOnlyList<string> Load();

    /// <summary>写入最近使用（落盘失败静默降级为会话内，不影响本次运行）。</summary>
    /// <param name="ids">命令 id 列表（最近在前）。</param>
    void Save(IReadOnlyList<string> ids);
}

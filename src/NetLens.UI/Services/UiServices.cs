namespace NetLens.UI.Services;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.Threading;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.Workspaces;

// UI 服务实现（UI 规范 §30.3）：只有本文件允许出现 Avalonia 类型；视图模型只经接口使用。
// 宿主统一经 UiHost 取当前主窗口，缺失时降级（返回 false / 空结果）而不是抛异常（§30.7）。

/// <summary>宿主定位：桌面主窗口（无宿主时各服务降级）。</summary>
internal static class UiHost
{
    /// <summary>当前主窗口；未启动桌面生命周期时为 <c>null</c>。</summary>
    internal static Window? MainWindow =>
        (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
}

/// <summary>Avalonia 调度器实现。</summary>
internal sealed class AvaloniaUiDispatcher : IUiDispatcher
{
    /// <inheritdoc />
    public bool CheckAccess() => Dispatcher.UIThread.CheckAccess();

    /// <inheritdoc />
    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    /// <inheritdoc />
    public Task InvokeAsync(Func<Task> action) =>
        CheckAccess() ? action() : Dispatcher.UIThread.InvokeAsync(action);
}

/// <summary>导航：路由即 <see cref="ShellPage"/>，带返回栈。</summary>
internal sealed class ShellNavigationService(ShellViewModel shell) : INavigationService
{
    private readonly Stack<ShellPage> _history = [];

    /// <inheritdoc />
    public ShellPage Current => shell.Page;

    /// <inheritdoc />
    public event EventHandler<ShellPage>? Navigated;

    /// <inheritdoc />
    public bool Navigate(ShellPage page)
    {
        if (page == shell.Page)
        {
            return false;
        }

        _history.Push(shell.Page);
        shell.Navigate(page);
        Navigated?.Invoke(this, page);
        return true;
    }

    /// <inheritdoc />
    public bool GoBack()
    {
        if (_history.Count == 0)
        {
            return false;
        }

        shell.Navigate(_history.Pop());
        Navigated?.Invoke(this, shell.Page);
        return true;
    }
}

/// <summary>模态确认/提示：无主窗口时按"放行"降级，不阻断操作。</summary>
internal sealed class DialogService(IUiDispatcher dispatcher) : IDialogService
{
    /// <inheritdoc />
    public Task<bool> ConfirmAsync(string title, string message, string confirmText = "确定", string cancelText = "取消") =>
        ShowAsync(title, message, confirmText, cancelText);

    /// <inheritdoc />
    public async Task AlertAsync(string title, string message, string closeText = "关闭") =>
        await ShowAsync(title, message, closeText, null).ConfigureAwait(true);

    private async Task<bool> ShowAsync(string title, string message, string confirmText, string? cancelText)
    {
        if (UiHost.MainWindow is not { } owner)
        {
            return true;
        }

        var confirmed = false;
        await dispatcher.InvokeAsync(async () =>
        {
            var window = new Window
            {
                Title = title,
                Width = 420,
                SizeToContent = SizeToContent.Height,
                CanResize = false,
                ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Ui.P.Surface,
            };
            var body = new StackPanel { Margin = new Thickness(18), Spacing = 14 };
            body.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Foreground = Ui.P.Text });
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8,
                HorizontalAlignment = HorizontalAlignment.Right,
            };
            buttons.Children.Add(ActionButton(confirmText, () => { confirmed = true; window.Close(); }));
            if (cancelText is not null)
            {
                buttons.Children.Add(ActionButton(cancelText, window.Close));
            }

            body.Children.Add(buttons);
            window.Content = body;
            await window.ShowDialog(owner).ConfigureAwait(true);
        }).ConfigureAwait(true);
        return confirmed;
    }

    private static Button ActionButton(string text, Action onClick)
    {
        var button = new Button { Content = text, MinWidth = 76, HorizontalContentAlignment = HorizontalAlignment.Center };
        button.Click += (_, _) => onClick();
        return button;
    }
}

/// <summary>通知中心：同码同文案去重，保留最近 100 条。</summary>
internal sealed class NotificationService(IUiDispatcher dispatcher) : INotificationService
{
    private const int MaxHistory = 100;
    private readonly List<UiNotification> _history = [];

    /// <inheritdoc />
    public IReadOnlyList<UiNotification> History => _history;

    /// <inheritdoc />
    public event EventHandler<UiNotification>? Notified;

    /// <inheritdoc />
    public void Show(UiNotificationLevel level, string code, string message)
    {
        if (_history.Exists(item => item.Code == code && item.Message == message))
        {
            return;
        }

        var notification = new UiNotification(level, code, message, DateTimeOffset.Now);
        _history.Add(notification);
        if (_history.Count > MaxHistory)
        {
            _history.RemoveAt(0);
        }

        if (dispatcher.CheckAccess())
        {
            Notified?.Invoke(this, notification);
        }
        else
        {
            dispatcher.Post(() => Notified?.Invoke(this, notification));
        }
    }

    /// <inheritdoc />
    public void Dismiss(string code) => _history.RemoveAll(item => item.Code == code);
}

/// <summary>忙碌状态：可嵌套计数；是否延迟 500 ms 再显示由视图按 <see cref="Changed"/> 决定。</summary>
internal sealed class ShellBusyService : IShellBusyService
{
    private int _depth;
    private string _title = string.Empty;
    private int _percent;

    /// <inheritdoc />
    public bool IsBusy => Volatile.Read(ref _depth) > 0;

    /// <inheritdoc />
    public string Title => _title;

    /// <inheritdoc />
    public int Percent => _percent;

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public IDisposable Begin(string title)
    {
        _title = title;
        _percent = 0;
        Interlocked.Increment(ref _depth);
        Changed?.Invoke(this, EventArgs.Empty);
        return new Lease(this);
    }

    /// <inheritdoc />
    public void Report(int percent)
    {
        _percent = Math.Clamp(percent, 0, 100);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void End()
    {
        if (Interlocked.Decrement(ref _depth) <= 0)
        {
            _title = string.Empty;
            _percent = 0;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    // ponytail: 状态字段无锁（服务按 UI 线程使用）；跨线程调用时接线方需自行调度，上限见 UI 规范 §30.7。
    private sealed class Lease(ShellBusyService owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owner.End();
        }
    }
}

/// <summary>外观与动效：改 <see cref="Application.RequestedThemeVariant"/>，不重建窗口。</summary>
internal sealed class ThemeService : IThemeService
{
    /// <inheritdoc />
    public UiAppearance Appearance { get; private set; } = UiAppearance.System;

    /// <inheritdoc />
    public UiMotionLevel Motion { get; private set; } = UiMotionLevel.Full;

    /// <inheritdoc />
    public Task ApplyAsync(UiAppearance appearance, UiMotionLevel motion)
    {
        Appearance = appearance;
        Motion = motion;
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = appearance switch
            {
                UiAppearance.Light => ThemeVariant.Light,
                UiAppearance.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }

        // ponytail: Motion 目前只记录（本项目为手写视图，无动效引擎）；接入动效后在此消费（§30.5）。
        return Task.CompletedTask;
    }
}

/// <summary>
/// 面板注册与显隐：显隐与坞宽委托 Kernel <see cref="WorkspaceLayoutService"/>（组合根接 JSON 存储，
/// 测试缺省内存存储），本类只维护 UI 层分区（Region）与注册快照。
/// </summary>
internal sealed class PanelService : IPanelService
{
    private readonly Dictionary<string, UiPanelDescriptor> _panels = [];
    private readonly WorkspaceLayoutService _layout;

    /// <param name="layout">Kernel 布局服务（缺省内存存储，不落盘）。</param>
    /// <param name="registry">Kernel 面板注册表（用于把已注册面板 Id 纳入布局可见集合）。</param>
    public PanelService(WorkspaceLayoutService? layout = null, IWorkspacePanelRegistry? registry = null)
    {
        _layout = layout ?? new WorkspaceLayoutService(new InMemoryWorkspacePanelStateStore());
        if (registry is not null)
        {
            _layout.Track(registry.All.Select(static panel => panel.Id));
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<UiPanelDescriptor> Panels => [.. _panels.Values];

    /// <inheritdoc />
    public event EventHandler? Changed;

    /// <inheritdoc />
    public WorkspaceLayoutService Layout => _layout;

    /// <inheritdoc />
    public double DockWidth
    {
        get => _layout.DockWidth;
        set
        {
            if (_layout.DockWidth.Equals(Math.Round(Math.Clamp(value, WorkspaceLayoutDefaults.MinDockWidth, WorkspaceLayoutDefaults.MaxDockWidth))))
            {
                return;
            }

            _layout.DockWidth = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <inheritdoc />
    public void Register(UiPanelDescriptor panel)
    {
        ArgumentNullException.ThrowIfNull(panel);
        // 注册方给的是默认值（可见），真正状态按布局记忆：关掉过的面板重启后仍关着。
        _layout.Track(panel.Id);
        _panels[panel.Id] = panel with { Visible = _layout.IsPanelVisible(panel.Id) };
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public bool SetVisible(string id, bool visible)
    {
        if (!_panels.TryGetValue(id, out var panel) || panel.Visible == visible)
        {
            return false;
        }

        _panels[id] = panel with { Visible = visible };
        _layout.SetPanelVisible(id, visible);
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }
}

/// <summary>剪贴板：无主窗口或剪贴板不可用返回 <c>false</c>（调用方提示，不静默）。</summary>
internal sealed class ClipboardService : IClipboardService
{
    /// <inheritdoc />
    public async Task<bool> SetTextAsync(string text)
    {
        if (string.IsNullOrEmpty(text) || UiHost.MainWindow?.Clipboard is not { } clipboard)
        {
            return false;
        }

        await clipboard.SetTextAsync(text).ConfigureAwait(true);
        return true;
    }
}

/// <summary>文件选择：走主窗口 <see cref="IStorageProvider"/>，返回本地路径。</summary>
internal sealed class FilePickerService : IFilePickerService
{
    /// <inheritdoc />
    public async Task<IReadOnlyList<string>> PickOpenAsync(UiFilePickerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (UiHost.MainWindow?.StorageProvider is not { CanOpen: true } storage)
        {
            return [];
        }

        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = options.Title,
            AllowMultiple = options.AllowMultiple,
            FileTypeFilter = FileTypes(options),
        }).ConfigureAwait(true);
        return [.. files.Select(file => file.TryGetLocalPath()).OfType<string>()];
    }

    /// <inheritdoc />
    public async Task<string?> PickSaveAsync(UiFilePickerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (UiHost.MainWindow?.StorageProvider is not { CanSave: true } storage)
        {
            return null;
        }

        var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = options.Title,
            FileTypeChoices = FileTypes(options),
        }).ConfigureAwait(true);
        return file?.TryGetLocalPath();
    }

    private static IReadOnlyList<FilePickerFileType>? FileTypes(UiFilePickerOptions options) =>
        options.Extensions is { Count: > 0 } extensions
            ? [new FilePickerFileType(options.Title) { Patterns = [.. extensions.Select(Pattern)] }]
            : null;

    private static string Pattern(string extension) => extension.StartsWith('*') ? extension : $"*{extension}";
}

/// <summary>快捷键注册表 + 冲突检测。</summary>
internal sealed class ShortcutService : IShortcutService
{
    private readonly List<UiShortcutBinding> _bindings = [];

    /// <inheritdoc />
    public IReadOnlyList<UiShortcutBinding> Bindings => _bindings;

    /// <inheritdoc />
    public void Register(UiShortcutBinding binding)
    {
        ArgumentNullException.ThrowIfNull(binding);
        // 同手势同命令重复登记（如每个详情坞各登记一次）不算冲突，只保留一条用于展示
        if (!_bindings.Contains(binding))
        {
            _bindings.Add(binding);
        }
    }

    /// <inheritdoc />
    public void Reset() => _bindings.Clear();

    /// <inheritdoc />
    public IReadOnlyList<UiShortcutConflict> Validate() =>
    [
        .. _bindings
            .GroupBy(binding => binding.Gesture, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1)
            .Select(group => new UiShortcutConflict(group.Key, [.. group.Select(binding => binding.Command)])),
    ];
}

/// <summary>本地化：zh-Hans / en 两张表，缺键回退键名。</summary>
internal sealed class LocalizationService : ILocalizationService
{
    private static readonly Dictionary<string, Dictionary<string, string>> Tables = new(StringComparer.OrdinalIgnoreCase)
    {
        ["zh-Hans"] = new()
        {
            ["app.title"] = "NetLens 网络包分析",
            ["action.confirm"] = "确定",
            ["action.cancel"] = "取消",
            ["action.copy"] = "复制文本",
            ["status.ready"] = "就绪",
            ["panel.empty"] = "暂无数据",
        },
        ["en"] = new()
        {
            ["app.title"] = "NetLens Packet Analyzer",
            ["action.confirm"] = "OK",
            ["action.cancel"] = "Cancel",
            ["action.copy"] = "Copy text",
            ["status.ready"] = "Ready",
            ["panel.empty"] = "No data",
        },
    };

    /// <inheritdoc />
    public string Culture { get; private set; } = "zh-Hans";

    /// <inheritdoc />
    public string this[string key] =>
        Tables.TryGetValue(Culture, out var table) && table.TryGetValue(key, out var text) ? text : key;

    /// <inheritdoc />
    public Task SwitchAsync(string culture)
    {
        if (Tables.ContainsKey(culture))
        {
            Culture = Tables.Keys.First(name => string.Equals(name, culture, StringComparison.OrdinalIgnoreCase));
        }

        return Task.CompletedTask;
    }
}

/// <summary>浮层宿主：把内容挂到主窗口 <see cref="OverlayLayer"/>。</summary>
internal sealed class OverlayService : IOverlayService
{
    private Control? _content;

    /// <inheritdoc />
    public bool IsOpen => _content is not null;

    /// <inheritdoc />
    public bool Show(object content)
    {
        CloseAll();
        if (UiHost.MainWindow is not { } window
            || content is not Control control
            || OverlayLayer.GetOverlayLayer(window) is not { } layer)
        {
            return false;
        }

        layer.Children.Add(control);
        _content = control;
        return true;
    }

    /// <inheritdoc />
    public void CloseAll()
    {
        if (_content?.Parent is Panel host)
        {
            host.Children.Remove(_content);
        }

        _content = null;
    }
}

/// <summary>错误呈现：可预期失败带原码，未处理异常统一 <c>UI-3001</c>。</summary>
internal sealed class UiErrorPresenter(INotificationService notifications) : IUiErrorPresenter
{
    /// <inheritdoc />
    public void Present(ErrorInfo error)
    {
        ArgumentNullException.ThrowIfNull(error);
        notifications.Show(UiNotificationLevel.Error, error.Code, error.Message);
    }

    /// <inheritdoc />
    public void PresentFatal(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        notifications.Show(UiNotificationLevel.Error, LogEvents.UiUnhandledException, $"未处理异常：{exception.Message}");
    }
}

/// <summary>
/// 13 个界面服务的聚合快照（组合根一次装配、窗口一次取用）：让视图只依赖一个注入点，
/// 又不暴露容器（禁止 Service Locator）。
/// </summary>
public sealed class UiServices(
    IUiDispatcher dispatcher,
    INavigationService navigation,
    IDialogService dialogs,
    INotificationService notifications,
    IShellBusyService busy,
    IThemeService theme,
    IPanelService panels,
    IClipboardService clipboard,
    IFilePickerService files,
    IShortcutService shortcuts,
    ILocalizationService localization,
    IOverlayService overlays,
    IUiErrorPresenter errors,
    PacketModifyService? modify = null,
    NetLens.Application.UseCases.ShowContextMenuUseCase? contextMenus = null,
    NetLens.Application.UseCases.ManagePacketBookmarksUseCase? bookmarks = null)
{
    /// <summary>UI 线程调度。</summary>
    public IUiDispatcher Dispatcher { get; } = dispatcher;

    /// <summary>页面导航。</summary>
    public INavigationService Navigation { get; } = navigation;

    /// <summary>确认 / 提示框。</summary>
    public IDialogService Dialogs { get; } = dialogs;

    /// <summary>通知中心。</summary>
    public INotificationService Notifications { get; } = notifications;

    /// <summary>全局忙碌状态。</summary>
    public IShellBusyService Busy { get; } = busy;

    /// <summary>外观与动效。</summary>
    public IThemeService Theme { get; } = theme;

    /// <summary>面板注册与显隐。</summary>
    public IPanelService Panels { get; } = panels;

    /// <summary>剪贴板。</summary>
    public IClipboardService Clipboard { get; } = clipboard;

    /// <summary>文件选择。</summary>
    public IFilePickerService Files { get; } = files;

    /// <summary>快捷键。</summary>
    public IShortcutService Shortcuts { get; } = shortcuts;

    /// <summary>本地化。</summary>
    public ILocalizationService Localization { get; } = localization;

    /// <summary>浮层宿主。</summary>
    public IOverlayService Overlays { get; } = overlays;

    /// <summary>错误呈现。</summary>
    public IUiErrorPresenter Errors { get; } = errors;

    /// <summary>改包 / 封包 / 回抓验证界面服务（F129；未接入时为 <c>null</c>）。</summary>
    public PacketModifyService? Modify { get; } = modify;

    /// <summary>上下文菜单用例（§24：包行 / 载荷选区的分组菜单模型；未接入时为 <c>null</c>）。</summary>
    public NetLens.Application.UseCases.ShowContextMenuUseCase? ContextMenus { get; } = contextMenus;

    /// <summary>包书签用例（F59：切换 / 查询包书签；未接入时为 <c>null</c>）。</summary>
    public NetLens.Application.UseCases.ManagePacketBookmarksUseCase? Bookmarks { get; } = bookmarks;
}

/// <summary>应用选择器对话框（§21.7.1，v3.117）：经主窗口弹出 <see cref="AppPickerDialog"/>（组合根单例视图模型）。</summary>
internal sealed class AppPickerDialogService(ShellViewModel shell) : IAppPickerDialogService
{
    /// <inheritdoc />
    public async Task<NetLens.Kernel.Models.AppCaptureSelection?> PickAsync(CancellationToken ct = default)
    {
        if (shell.Picker is not { } picker || UiHost.MainWindow is not { } owner)
        {
            return null;
        }

        picker.Reset();
        var dialog = new AppPickerDialog(picker);
        return await dialog.ShowDialog<NetLens.Kernel.Models.AppCaptureSelection?>(owner).ConfigureAwait(true);
    }
}

/// <summary>独立窗口启动（v3.117）：追踪流窗口与改包 / 封包对话框由视图层创建，视图模型只发命令。</summary>
internal sealed class ShellWindowService(
    ShellViewModel shell,
    IClipboardService clipboard,
    INotificationService notifications,
    PacketModifyService? modify) : IShellWindowService
{
    /// <inheritdoc />
    public void OpenFollow(long sessionId) => new FollowStreamWindow(shell.Follow, sessionId, clipboard).Show();

    /// <inheritdoc />
    public void OpenModify(long packetId, long sequence, long? sessionId, string? flow)
    {
        if (modify is null)
        {
            notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, "改包服务未接入");
            return;
        }

        var dialog = new PacketModifyDialog(modify, packetId, sequence, sessionId, flow);
        if (UiHost.MainWindow is { } owner)
        {
            dialog.Show(owner);
        }
        else
        {
            dialog.Show();
        }
    }
}

/// <summary>命令面板最近使用记录（§29.15，v3.117）：JSON 文件落盘 <c>%LOCALAPPDATA%/NetLens/ui-cmd-recent.json</c>。</summary>
internal sealed class JsonCommandRecentStore : ICommandRecentStore
{
    private readonly string _path;

    /// <summary>构造记录存储。</summary>
    /// <param name="path">记录文件路径（缺省 <c>%LOCALAPPDATA%/NetLens/ui-cmd-recent.json</c>）。</param>
    public JsonCommandRecentStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "NetLens",
            "ui-cmd-recent.json");
    }

    /// <inheritdoc />
    public IReadOnlyList<string> Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return [];
            }

            return System.Text.Json.JsonSerializer.Deserialize<List<string>>(File.ReadAllText(_path)) ?? [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or NotSupportedException)
        {
            return [];
        }
    }

    /// <inheritdoc />
    public void Save(IReadOnlyList<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_path, System.Text.Json.JsonSerializer.Serialize(ids));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            // 最近使用落盘失败不影响本次运行。
        }
    }
}

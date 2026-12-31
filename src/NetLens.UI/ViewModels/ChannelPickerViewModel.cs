namespace NetLens.UI;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI.Services;

/// <summary>左侧选择列表行（网卡 / 应用）：勾选态、图标、主副标题、标签或 PID、提示与点击命令。</summary>
/// <param name="Id">行标识（网卡 Id / 应用 PID）。</param>
/// <param name="Name">主标题（网卡名 / 应用名）。</param>
/// <param name="SubText">副标题（地址 / 描述 / 应用路径）。</param>
/// <param name="Icon">图标名（网卡运行态 pulse / stop；应用为空）。</param>
/// <param name="IconOn">图标是否正常色（网卡在线）。</param>
/// <param name="Selected">是否勾选。</param>
/// <param name="Tag">尾部标签（主选 / 离线；应用为空）。</param>
/// <param name="TagWarn">标签是否警告色（离线）。</param>
/// <param name="Meta">主标题右侧等宽小字（应用 PID；网卡为空）。</param>
/// <param name="Tooltip">悬停提示。</param>
/// <param name="Command">点击命令。</param>
internal sealed record PickerRow(
    string Id,
    string Name,
    string SubText,
    string Icon,
    bool IconOn,
    bool Selected,
    string? Tag,
    bool TagWarn,
    string? Meta,
    string Tooltip,
    ICommand Command);

/// <summary>
/// 左侧选择列表视图模型（原型 <c>renderNicPicker</c> / <c>renderAppPicker</c> §29.15）：
/// 网卡 / 应用两种模式的行投影（已选置顶、运行态 / 主选 / 离线标签、应用搜索过滤）、折叠细轨状态与刷新 / 获取进程命令。
/// 视图只按 <see cref="Rows"/> 渲染列表并把 <see cref="AppFilter"/> 绑定到搜索框。
/// </summary>
internal sealed class ChannelPickerViewModel : ObservableObject, IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly ShellCommandService _commands;
    private readonly IUiDispatcher _dispatcher;
    private List<PickerRow> _rows = [];
    private bool _visible;
    private bool _collapsed;
    private string _kind = "nic";
    private string _title = "网卡列表";
    private string _countText = "0 张";
    private string _railCount = "0";
    private string _railTip = "网卡 0 张";
    private string _emptyText = string.Empty;
    private string _appFilter = string.Empty;
    private bool _disposed;

    /// <summary>构造左侧选择列表视图模型并完成首次投影。</summary>
    /// <param name="shell">外壳视图模型（页面 / 抓包 / 目标条）。</param>
    /// <param name="commands">外壳命令服务（获取进程 / 异常兜底）。</param>
    /// <param name="dispatcher">UI 线程调度（服务契约，§30.3）。</param>
    public ChannelPickerViewModel(ShellViewModel shell, ShellCommandService commands, IUiDispatcher dispatcher)
    {
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(dispatcher);
        _shell = shell;
        _commands = commands;
        _dispatcher = dispatcher;
        ToggleCollapsedCommand = new RelayCommand(ToggleCollapsed);
        RefreshCommand = new AsyncCommand(RefreshAsync);
        PickAppsCommand = new AsyncCommand(() => _commands.PickStartupAppsAsync());
        _shell.PropertyChanged += OnShellChanged;
        _shell.Capture.PropertyChanged += OnCaptureChanged;
        _shell.Capture.Interfaces.CollectionChanged += OnInterfacesChanged;
        _shell.Capture.RunningApps.CollectionChanged += OnAppsChanged;
        _shell.TargetsBar.PropertyChanged += OnTargetsBarChanged;
        Update();
    }

    /// <summary>是否显示左侧列表（仅网卡 / 应用通道页）。</summary>
    public bool Visible => _visible;

    /// <summary>是否折叠为 34px 细轨。</summary>
    public bool Collapsed => _collapsed;

    /// <summary>模式：<c>nic</c> 或 <c>app</c>。</summary>
    public string Kind => _kind;

    /// <summary>列表标题（网卡列表 / 应用列表）。</summary>
    public string Title => _title;

    /// <summary>标题右侧计数文本（「N 张」/「运行中 N 个」）。</summary>
    public string CountText => _countText;

    /// <summary>折叠细轨上的数量。</summary>
    public string RailCount => _railCount;

    /// <summary>折叠细轨数量的悬停提示（「网卡 N 张」/「应用 N 个」）。</summary>
    public string RailTip => _railTip;

    /// <summary>展开按钮悬停提示（「显示网卡列表」/「显示应用列表」）。</summary>
    public string ExpandTip => _kind == "nic" ? "显示网卡列表" : "显示应用列表";

    /// <summary>是否显示搜索框（应用模式）。</summary>
    public bool ShowSearch => _kind == "app";

    /// <summary>空列表提示。</summary>
    public string EmptyText => _emptyText;

    /// <summary>是否有行（无行时显示 <see cref="EmptyText"/>）。</summary>
    public bool HasRows => _rows.Count > 0;

    /// <summary>当前行列表。</summary>
    public IReadOnlyList<PickerRow> Rows => _rows;

    /// <summary>应用搜索文本（变化时重算行列表）。</summary>
    public string AppFilter
    {
        get => _appFilter;
        set
        {
            var next = value ?? string.Empty;
            if (string.Equals(_appFilter, next, StringComparison.Ordinal))
            {
                return;
            }

            _appFilter = next;
            OnPropertyChanged();
            Update();
        }
    }

    /// <summary>折叠 / 展开左侧列表命令。</summary>
    public RelayCommand ToggleCollapsedCommand { get; }

    /// <summary>刷新当前列表命令（网卡 / 运行中应用）。</summary>
    public AsyncCommand RefreshCommand { get; }

    /// <summary>获取系统进程（应用选择器）命令。</summary>
    public AsyncCommand PickAppsCommand { get; }

    /// <summary>折叠 / 展开左侧列表（顶栏列表图标与列表头隐藏按钮共用）。</summary>
    public void ToggleCollapsed()
    {
        _collapsed = !_collapsed;
        OnPropertyChanged(nameof(Collapsed));
        Update();
    }

    /// <summary>按当前状态重算可见性、标题、计数与行列表（幂等；可测试直接调用）。</summary>
    public void Update()
    {
        var page = _shell.Page;
        var capture = _shell.Capture;
        var show = _shell.IsChannelPage && page is ShellPage.Nic or ShellPage.App;
        var kind = page == ShellPage.App ? "app" : "nic";
        SetField(ref _visible, show, nameof(Visible));
        SetField(ref _kind, kind, nameof(Kind));
        if (!show)
        {
            return;
        }

        if (kind == "nic")
        {
            SetField(ref _title, "网卡列表", nameof(Title));
            SetField(ref _countText, $"{capture.Interfaces.Count.ToString(CultureInfo.InvariantCulture)} 张", nameof(CountText));
            SetField(ref _railCount, capture.Interfaces.Count.ToString(CultureInfo.InvariantCulture), nameof(RailCount));
            SetField(ref _railTip, $"网卡 {capture.Interfaces.Count.ToString(CultureInfo.InvariantCulture)} 张", nameof(RailTip));
            SetField(ref _emptyText, "未发现可抓包接口（需要 Npcap + 管理员权限）", nameof(EmptyText));
            SetField(ref _rows, BuildNicRows(), nameof(Rows));
        }
        else
        {
            // 列表只承载“进程窗口里选中的程序”，不再铺开全部运行进程（数百行里挑目标既慢又易错选）。
            var selectedApps = ResolveSelectedApps();
            var count = selectedApps.Count.ToString(CultureInfo.InvariantCulture);
            SetField(ref _title, "应用列表", nameof(Title));
            SetField(ref _countText, $"已选 {count} 个", nameof(CountText));
            SetField(ref _railCount, count, nameof(RailCount));
            SetField(ref _railTip, $"已选应用 {count} 个", nameof(RailTip));
            SetField(ref _rows, BuildAppRows(selectedApps), nameof(Rows));
        }

        OnPropertyChanged(nameof(ShowSearch));
        OnPropertyChanged(nameof(ExpandTip));
        OnPropertyChanged(nameof(HasRows));
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _shell.PropertyChanged -= OnShellChanged;
        _shell.Capture.PropertyChanged -= OnCaptureChanged;
        _shell.Capture.Interfaces.CollectionChanged -= OnInterfacesChanged;
        _shell.Capture.RunningApps.CollectionChanged -= OnAppsChanged;
        _shell.TargetsBar.PropertyChanged -= OnTargetsBarChanged;
    }

    private List<PickerRow> BuildNicRows()
    {
        var capture = _shell.Capture;
        var capturing = capture.IsCapturing && !capture.IsAppMode;

        // 已选网卡置顶（主选在前），未选按系统顺序跟随，避免已选项被长列表埋没。
        var ordered = new List<NetworkInterfaceDto>(capture.Interfaces.Count);
        foreach (var picked in capture.SelectedInterfaces)
        {
            var match = capture.Interfaces.FirstOrDefault(item => string.Equals(item.Id, picked.Id, StringComparison.Ordinal));
            if (match is not null)
            {
                ordered.Add(match);
            }
        }

        foreach (var iface in capture.Interfaces)
        {
            if (!ordered.Any(item => string.Equals(item.Id, iface.Id, StringComparison.Ordinal)))
            {
                ordered.Add(iface);
            }
        }

        var rows = new List<PickerRow>(ordered.Count);
        foreach (var iface in ordered)
        {
            var on = capture.SelectedInterfaces.Any(item => string.Equals(item.Id, iface.Id, StringComparison.Ordinal));
            var subText = iface.Addresses.Count > 0
                ? string.Join(" · ", iface.Addresses.Take(2))
                : iface.Description is { Length: > 0 } description && !string.Equals(description, iface.Name, StringComparison.Ordinal)
                    ? description
                    : "无地址";
            string? tag = null;
            var tagWarn = false;
            if (iface.IsPrimary)
            {
                tag = "主选";
            }
            else if (!iface.IsUp)
            {
                tag = "离线";
                tagWarn = true;
            }

            var tip = iface.Description is { Length: > 0 } tipDescription && !string.Equals(tipDescription, iface.Name, StringComparison.Ordinal)
                ? $"{iface.Name} · {tipDescription}{(capturing ? " · 抓包中可热增删" : string.Empty)}"
                : $"{iface.Name}{(capturing ? " · 抓包中可热增删" : string.Empty)}";
            var captured = iface;
            rows.Add(new PickerRow(
                iface.Id,
                iface.Name,
                subText,
                iface.IsUp ? "pulse" : "stop",
                iface.IsUp,
                on,
                tag,
                tagWarn,
                null,
                tip,
                new AsyncCommand(() => _commands.RunSafeAsync(() => capture.ToggleInterfaceDuringCaptureAsync(captured)))));
        }

        return rows;
    }

    /// <summary>
    /// 当前「已选程序」：抓包中取目标条 chips（固定实例按 PID、身份目标按 AppId，名称身份补名称选择器），
    /// 未抓包取进程选择窗口的待选结果 <see cref="CaptureViewModel.AppSelection"/>。
    /// </summary>
    private AppCaptureSelection? CurrentAppSelection()
    {
        var bar = _shell.TargetsBar;
        if (!bar.IsActive)
        {
            return _shell.Capture.AppSelection;
        }

        var selectors = new List<string>();
        var appIds = new List<string>();
        foreach (var chip in bar.Chips)
        {
            if (chip.IsPinned)
            {
                selectors.AddRange(chip.Pids.Select(pid => $"pid:{pid.ToString(CultureInfo.InvariantCulture)}"));
            }
            else if (chip.AppId.StartsWith("win:name:", StringComparison.Ordinal))
            {
                // 名称身份目标：进程带路径后派生的 AppId 会不同，补一条名称选择器兜底匹配。
                selectors.Add(chip.Name);
            }
            else
            {
                appIds.Add(chip.AppId);
            }
        }

        return new AppCaptureSelection(
            Selectors: selectors.Count == 0 ? null : selectors,
            AppIds: appIds.Count == 0 ? null : appIds);
    }

    /// <summary>已选程序在运行进程表中的实例（列表内容来源；未选择时返回空，不再回退到全部进程）。</summary>
    private List<RunningAppDto> ResolveSelectedApps()
    {
        var capture = _shell.Capture;
        if (CurrentAppSelection() is not { } selection)
        {
            // 兼容旧单选路径（SelectedApp）：没有选择器结果时至少展示当前单选的程序。
            return capture.SelectedApp is { } single ? [single] : [];
        }

        return capture.RunningApps.Where(app => MatchesSelection(app, selection)).ToList();
    }

    internal static bool MatchesSelection(RunningAppDto app, AppCaptureSelection selection)
    {
        if (selection.Selectors is { Count: > 0 } selectors && selectors.Any(selector => MatchesSelector(selector, app)))
        {
            return true;
        }

        return selection.AppIds is { Count: > 0 } appIds && appIds.Any(appId => MatchesAppId(appId, app));
    }

    internal static bool MatchesAppId(string appId, RunningAppDto app) =>
        string.Equals(appId, AppIdentityFactory.Create(app.Name, app.Path), StringComparison.Ordinal)
        || string.Equals(appId, AppIdentityFactory.CreateForName(app.Name), StringComparison.Ordinal);

    internal static bool MatchesSelector(string selector, RunningAppDto app)
    {
        var text = selector.Trim();
        if (text.Length == 0)
        {
            return false;
        }

        if (text.StartsWith("pid:", StringComparison.OrdinalIgnoreCase))
        {
            return int.TryParse(text.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) && pid == app.Pid;
        }

        if (text[0] == '#' || int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out _))
        {
            // 列表序号选择器依赖“全部运行进程”的序号，裁剪后的列表无法回推，按不匹配处理。
            return false;
        }

        if (text.Contains('\\', StringComparison.Ordinal) || text.Contains('/', StringComparison.Ordinal))
        {
            return AppIdentityFactory.TryNormalizePath(text) is { } wanted
                && string.Equals(wanted, AppIdentityFactory.TryNormalizePath(app.Path), StringComparison.Ordinal);
        }

        return string.Equals(AppIdentityFactory.NormalizeName(text), AppIdentityFactory.NormalizeName(app.Name), StringComparison.Ordinal);
    }

    private static bool MatchesKeyword(RunningAppDto app, string filter) =>
        app.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || app.Pid.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal)
        || (app.Path?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false);

    private List<PickerRow> BuildAppRows(List<RunningAppDto> selectedApps)
    {
        var capture = _shell.Capture;
        var bar = _shell.TargetsBar;
        var filter = _appFilter.Trim();
        if (selectedApps.Count == 0)
        {
            SetField(ref _emptyText, "尚未选择程序：点「获取进程」在进程窗口里挑选要抓包的程序", nameof(EmptyText));
            return [];
        }

        var apps = filter.Length == 0
            ? [.. selectedApps]
            : selectedApps.Where(app => MatchesKeyword(app, filter)).ToList();
        if (apps.Count == 0)
        {
            SetField(ref _emptyText, $"已选程序中没有匹配「{filter}」的实例", nameof(EmptyText));
            return [];
        }

        var rows = new List<PickerRow>(apps.Count);
        foreach (var app in apps)
        {
            var captured = app;
            AppChipVm? chip = null;
            if (bar.IsActive)
            {
                chip = bar.Chips.FirstOrDefault(item => item.Pids.Contains(app.Pid)
                    || (!item.IsPinned && string.Equals(item.Name, app.Name, StringComparison.OrdinalIgnoreCase)));
            }

            var appId = chip?.AppId;
            ICommand command = bar.IsActive && appId is { Length: > 0 } id
                ? new AsyncCommand(() => _commands.RunSafeAsync(() => bar.RemoveAppAsync(id)))
                : new RelayCommand(() => RemoveSelectedApp(captured));

            rows.Add(new PickerRow(
                app.Pid.ToString(CultureInfo.InvariantCulture),
                app.Name,
                app.Path ?? string.Empty,
                string.Empty,
                false,
                true,
                null,
                false,
                $"PID {app.Pid.ToString(CultureInfo.InvariantCulture)}",
                app.Path is { Length: > 0 } path
                    ? $"{app.Name} · PID {app.Pid.ToString(CultureInfo.InvariantCulture)} · {path}（点击移出目标）"
                    : $"{app.Name} · PID {app.Pid.ToString(CultureInfo.InvariantCulture)}（点击移出目标）",
                command));
        }

        return rows;
    }

    /// <summary>未抓包时把某个实例移出待选结果（按 PID / 名称 / 路径匹配选择器与 AppId）。</summary>
    private void RemoveSelectedApp(RunningAppDto app)
    {
        var capture = _shell.Capture;
        if (capture.AppSelection is not { } selection)
        {
            if (capture.SelectedApp?.Pid == app.Pid)
            {
                capture.SelectedApp = null;
            }

            return;
        }

        var selectors = (selection.Selectors ?? []).Where(item => !MatchesSelector(item, app)).ToList();
        var appIds = (selection.AppIds ?? []).Where(item => !MatchesAppId(item, app)).ToList();
        var next = selection with
        {
            Selectors = selectors.Count == 0 ? null : selectors,
            AppIds = appIds.Count == 0 ? null : appIds,
        };
        capture.ApplyAppSelection(next.Selectors is null && next.AppIds is null ? null : next);
    }

    private async Task RefreshAsync()
    {
        if (_shell.Page == ShellPage.App)
        {
            await _commands.RunSafeAsync(() => _shell.Capture.RefreshAppsAsync()).ConfigureAwait(true);
        }
        else
        {
            await _commands.RunSafeAsync(() => _shell.Capture.RefreshInterfacesAsync()).ConfigureAwait(true);
        }
    }

    private void SetField<T>(ref T field, T value, string propertyName)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return;
        }

        field = value;
        OnPropertyChanged(propertyName);
    }

    private void OnShellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.Page))
        {
            Update();
        }
    }

    private void OnCaptureChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.IsCapturing)
            or nameof(CaptureViewModel.SelectedInterface)
            or nameof(CaptureViewModel.SelectedInterfaces)
            or nameof(CaptureViewModel.SelectedApp)
            or nameof(CaptureViewModel.SelectedMode)
            or nameof(CaptureViewModel.DriverText)
            or nameof(CaptureViewModel.HasAppSelection))
        {
            Update();
        }
    }

    private void OnInterfacesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_shell.Page == ShellPage.Nic)
        {
            Update();
        }
    }

    private void OnAppsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_shell.Page == ShellPage.App)
        {
            Update();
        }
    }

    private void OnTargetsBarChanged(object? sender, PropertyChangedEventArgs e)
    {
        // 范围事件可能来自抓包线程：统一投递到 UI 线程重算列表；统计 / 状态文本每 500ms 刷新，不重建列表（避免打断搜索框输入）。
        if (e.PropertyName is nameof(CaptureTargetsBarViewModel.Chips)
            or nameof(CaptureTargetsBarViewModel.IsActive)
            or nameof(CaptureTargetsBarViewModel.IncludeChildren)
            or nameof(CaptureTargetsBarViewModel.IncludeFutureInstances))
        {
            _dispatcher.Post(() =>
            {
                if (!_disposed)
                {
                    Update();
                }
            });
        }
    }
}

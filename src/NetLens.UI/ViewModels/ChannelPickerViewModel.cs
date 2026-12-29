namespace NetLens.UI;

using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows.Input;
using NetLens.Application.Dto;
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
            SetField(ref _title, "应用列表", nameof(Title));
            SetField(ref _countText, $"运行中 {capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个", nameof(CountText));
            SetField(ref _railCount, capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture), nameof(RailCount));
            SetField(ref _railTip, $"应用 {capture.RunningApps.Count.ToString(CultureInfo.InvariantCulture)} 个", nameof(RailTip));
            SetField(ref _rows, BuildAppRows(), nameof(Rows));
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

    private List<PickerRow> BuildAppRows()
    {
        var capture = _shell.Capture;
        var bar = _shell.TargetsBar;
        var filter = _appFilter.Trim();
        var apps = capture.RunningApps
            .Where(app => filter.Length == 0
                || app.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)
                || app.Pid.ToString(CultureInfo.InvariantCulture).Contains(filter, StringComparison.Ordinal)
                || (app.Path?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        if (apps.Count == 0)
        {
            var empty = capture.RunningApps.Count == 0
                ? "未发现运行中应用（可点「刷新」）"
                : $"没有匹配「{filter}」的应用";
            SetField(ref _emptyText, empty, nameof(EmptyText));
            return [];
        }

        // 已选目标置顶（未选按名称 / PID 原顺序跟随），避免已选项被 200+ 行埋没。
        var selected = apps
            .Select(app =>
            {
                AppChipVm? chip = null;
                if (bar.IsActive)
                {
                    chip = bar.Chips.FirstOrDefault(item => item.Pids.Contains(app.Pid)
                        || (!item.IsPinned && string.Equals(item.Name, app.Name, StringComparison.OrdinalIgnoreCase)));
                }

                var on = bar.IsActive ? chip is not null : capture.SelectedApp?.Pid == app.Pid;
                return (App: app, Chip: chip, Selected: on);
            })
            .OrderByDescending(item => item.Selected)
            .ToList();

        var rows = new List<PickerRow>(selected.Count);
        foreach (var entry in selected)
        {
            var app = entry.App;
            var on = entry.Selected;
            var captured = app;
            ICommand command;
            if (bar.IsActive)
            {
                var appId = entry.Chip?.AppId;
                command = new AsyncCommand(() => _commands.RunSafeAsync(() => on && appId is { Length: > 0 } id ? bar.RemoveAppAsync(id) : bar.AddAppAsync(captured.Pid)));
            }
            else
            {
                command = new RelayCommand(() => capture.SelectedApp = on ? null : captured);
            }

            rows.Add(new PickerRow(
                app.Pid.ToString(CultureInfo.InvariantCulture),
                app.Name,
                app.Path ?? string.Empty,
                string.Empty,
                false,
                on,
                null,
                false,
                $"PID {app.Pid.ToString(CultureInfo.InvariantCulture)}",
                app.Path is { Length: > 0 } path ? $"{app.Name} · PID {app.Pid.ToString(CultureInfo.InvariantCulture)} · {path}" : $"{app.Name} · PID {app.Pid.ToString(CultureInfo.InvariantCulture)}",
                command));
        }

        return rows;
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

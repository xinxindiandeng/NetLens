namespace NetLens.UI;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Models;

/// <summary>
/// 应用选择器条目（§5 / §21.7.1）：按 AppId 聚合的运行实例（多开合并显示实例数与 PID 列表）。
/// 条目自身只承载只读投影与勾选态；选择集合由 <see cref="AppPickerViewModel"/> 统一维护。
/// </summary>
public sealed class AppCandidateVm : ObservableObject
{
    private bool _isSelected;

    /// <summary>由应用候选 DTO 构造条目。</summary>
    /// <param name="candidate">应用候选（AppId / 名称 / 路径 / 运行实例 / 发布者 / 窗口 / 提升态）。</param>
    /// <param name="isSystem">是否位于系统目录（展示“系统”标签用；过滤仍由用例按 IncludeSystem 决定）。</param>
    public AppCandidateVm(AppCandidateDto candidate, bool isSystem)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        AppId = candidate.AppId;
        Name = candidate.Name;
        Path = candidate.Path;
        Instances = candidate.Instances ?? [];
        IsSystem = isSystem;
        Publisher = candidate.Publisher;
        HasWindow = candidate.HasWindow;
        IsElevated = candidate.IsElevated;
    }

    /// <summary>应用身份（由 <c>AppIdentityFactory</c> 唯一生成；勾选集合与身份目标以此为主键）。</summary>
    public string AppId { get; }

    /// <summary>规范化应用名（去 <c>.exe</c>、小写）。</summary>
    public string Name { get; }

    /// <summary>首个可读实例的完整路径（不可读时为 <c>null</c>）。</summary>
    public string? Path { get; }

    /// <summary>运行中实例快照（按 PID 升序）。</summary>
    public IReadOnlyList<AppCandidateInstanceDto> Instances { get; }

    /// <summary>是否位于系统目录（仅展示标签，是否可见由 <see cref="AppPickerViewModel.IncludeSystem"/> 经用例过滤）。</summary>
    public bool IsSystem { get; }

    /// <summary>发布者（文件版本公司名；读不到时为 <c>null</c>）。</summary>
    public string? Publisher { get; }

    /// <summary>是否至少一个运行实例有可见顶层窗口（不读取窗口标题）。</summary>
    public bool HasWindow { get; }

    /// <summary>是否至少一个运行实例以管理员提升态运行。</summary>
    public bool IsElevated { get; }

    /// <summary>运行中实例数（多开合并展示）。</summary>
    public int InstanceCount => Instances.Count;

    /// <summary>是否被勾选（仅选择器内部写入）。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        internal set
        {
            if (SetProperty(ref _isSelected, value))
            {
                OnPropertyChanged(nameof(SelectionMark));
            }
        }
    }

    /// <summary>勾选标记文本（供列表行直接渲染，不依赖主题绑定）。</summary>
    public string SelectionMark => IsSelected ? "已选" : "未选";

    /// <summary>实例说明：PID 升序列表（多实例前缀“N 个实例”）。</summary>
    public string InstanceText
    {
        get
        {
            if (Instances.Count == 0)
            {
                return "无运行实例";
            }

            var pids = string.Join(", ", Instances.Select(instance => instance.Pid.ToString(CultureInfo.InvariantCulture)));
            return Instances.Count > 1
                ? $"{Instances.Count.ToString(CultureInfo.InvariantCulture)} 个实例 · PID {pids}"
                : $"PID {pids}";
        }
    }

    /// <summary>路径展示文本（路径不可读时给出明确说明而非留空）。</summary>
    public string PathText => string.IsNullOrWhiteSpace(Path) ? "路径不可读" : Path!;

    /// <summary>系统应用标签（非系统应用为空字符串）。</summary>
    public string SystemLabel => IsSystem ? "系统" : string.Empty;

    /// <summary>发布者展示文本（读不到时给出明确说明而非留空）。</summary>
    public string PublisherText => string.IsNullOrWhiteSpace(Publisher) ? "发布者未知" : $"发布者：{Publisher}";

    /// <summary>窗口标签文本（供列表行直接渲染）。</summary>
    public string WindowLabel => HasWindow ? "有窗口" : "无窗口";

    /// <summary>提升态标签文本（非管理员为空字符串）。</summary>
    public string ElevationLabel => IsElevated ? "管理员" : string.Empty;
}

/// <summary>
/// 应用选择器视图模型（§5 / §21.7.1）：经 <see cref="ListCapturableAppsUseCase"/> 列出运行中应用
/// （不直接读进程表），支持搜索、含系统应用、多选、包含子进程 / 包含未来新实例 / 排除列表选项，
/// 确认后生成 <see cref="AppCaptureSelection"/>（固定实例或应用身份目标 + 排除项）。
/// 勾选集合跨刷新/搜索保留；无候选时给出可读状态文本而不抛异常。
/// </summary>
public sealed class AppPickerViewModel : ObservableObject
{
    private static readonly char[] ExcludeSeparators = [',', '，', ';', '；', '\n', '\r'];

    private readonly ListCapturableAppsUseCase? _list;
    private readonly HashSet<string> _selected = new(StringComparer.Ordinal);
    private readonly List<string> _selectedOrder = [];
    private readonly Dictionary<string, AppCandidateDto> _known = new(StringComparer.Ordinal);
    private readonly List<(AppCandidateDto Item, bool IsSystem)> _loaded = [];
    private IReadOnlyList<AppCandidateVm> _apps = [];
    private string _search = string.Empty;
    private bool _includeBackground = true;
    private bool _includeSystem;
    private bool _onlyWithWindow;
    private bool _includeChildren;
    private bool _includeFutureInstances = true;
    private string _excludeText = string.Empty;
    private bool _isLoading;
    private bool _isAvailable = true;
    private string? _unavailableReason;
    private string _statusText = "尚未加载应用列表。";

    /// <summary>构造应用选择器视图模型。</summary>
    /// <param name="list">可抓取应用列表用例（可空；缺失时刷新给出可读失败提示）。</param>
    public AppPickerViewModel(ListCapturableAppsUseCase? list = null)
    {
        _list = list;
        RefreshCommand = new AsyncCommand(() => RefreshAsync());
        SearchCommand = new AsyncCommand(() => RefreshAsync());
        ClearCommand = new RelayCommand(Clear);
        ConfirmCommand = new RelayCommand(Confirm);
        ToggleSelectCommand = new RelayCommand<AppCandidateVm>(candidate =>
        {
            if (candidate is not null)
            {
                ToggleSelect(candidate);
            }
        });
        SelectWindowCommand = new RelayCommand<AppCandidateVm>(candidate =>
        {
            if (candidate is not null)
            {
                SelectOnly(candidate);
            }
        });
    }

    /// <summary>确认成功时触发（携带生成的 <see cref="AppCaptureSelection"/>；对话框据此关闭并返回结果）。</summary>
    public event EventHandler<AppCaptureSelection>? Confirmed;

    /// <summary>搜索关键字（提交 <see cref="SearchCommand"/> 或 <see cref="RefreshAsync"/> 时下发用例）。</summary>
    public string Search
    {
        get => _search;
        set => SetProperty(ref _search, value ?? string.Empty);
    }

    /// <summary>
    /// 是否包含后台应用：关闭时仅在本地可见列表中保留有可见顶层窗口的应用
    /// （按平台目录的窗口存在性近似“前台/后台”，不读取窗口标题与焦点状态）。
    /// </summary>
    public bool IncludeBackground
    {
        get => _includeBackground;
        set
        {
            if (SetProperty(ref _includeBackground, value))
            {
                Apps = BuildVisibleApps();
                OnPropertyChanged(nameof(FilterNote));
                if (_loaded.Count > 0)
                {
                    UpdateLoadedStatus();
                }
            }
        }
    }

    /// <summary>是否包含系统目录应用（下发 <see cref="ListCapturableAppsQuery.IncludeSystem"/> 由用例过滤）。</summary>
    public bool IncludeSystem
    {
        get => _includeSystem;
        set => SetProperty(ref _includeSystem, value);
    }

    /// <summary>
    /// 是否仅显示有窗口的应用：下发 <see cref="ListCapturableAppsQuery.OnlyWithWindow"/> 由用例按
    /// “至少一个实例有可见顶层窗口”过滤（近似前台过滤；需刷新后生效）。
    /// </summary>
    public bool OnlyWithWindow
    {
        get => _onlyWithWindow;
        set
        {
            if (SetProperty(ref _onlyWithWindow, value))
            {
                OnPropertyChanged(nameof(FilterNote));
            }
        }
    }

    /// <summary>是否包含目标进程的子进程树（写入生成的选择）。</summary>
    public bool IncludeChildren
    {
        get => _includeChildren;
        set => SetProperty(ref _includeChildren, value);
    }

    /// <summary>
    /// 是否按应用身份匹配（含未来新实例）。<c>true</c> 时生成身份目标（AppId）；
    /// <c>false</c> 时固定为当前运行实例（<c>pid:&lt;PID&gt;</c> 选择器），新实例不再自动加入。
    /// </summary>
    public bool IncludeFutureInstances
    {
        get => _includeFutureInstances;
        set
        {
            if (SetProperty(ref _includeFutureInstances, value))
            {
                OnPropertyChanged(nameof(SelectedTargets));
            }
        }
    }

    /// <summary>排除列表文本（逗号 / 分号 / 换行分隔；匹配已知 AppId 的记为排除应用，其余按选择器解析）。</summary>
    public string ExcludeText
    {
        get => _excludeText;
        set => SetProperty(ref _excludeText, value ?? string.Empty);
    }

    /// <summary>当前可见的应用候选（按名称、路径、AppId 排序；刷新时整体替换）。</summary>
    public IReadOnlyList<AppCandidateVm> Apps
    {
        get => _apps;
        private set
        {
            if (SetProperty(ref _apps, value))
            {
                OnPropertyChanged(nameof(HasApps));
            }
        }
    }

    /// <summary>当前是否可见候选。</summary>
    public bool HasApps => Apps.Count > 0;

    /// <summary>已选应用 AppId 集合（跨搜索/刷新保留，仅保留已被勾选的条目）。</summary>
    public IReadOnlySet<string> SelectedAppIds => new HashSet<string>(_selectedOrder, StringComparer.Ordinal);

    /// <summary>
    /// 当前勾选生成的抓取目标：含未来实例时为身份目标（<c>Pid = null</c>、<c>IsPinned = false</c>）；
    /// 否则为每个运行实例各生成一个固定实例目标（<c>Label = "pid:&lt;PID&gt;"</c>）。
    /// </summary>
    public IReadOnlyList<AppTargetDto> SelectedTargets
    {
        get
        {
            if (_selectedOrder.Count == 0)
            {
                return [];
            }

            var targets = new List<AppTargetDto>();
            foreach (var appId in _selectedOrder)
            {
                if (!_known.TryGetValue(appId, out var candidate))
                {
                    continue;
                }

                if (IncludeFutureInstances)
                {
                    targets.Add(new AppTargetDto(appId, candidate.Name, candidate.Path, Pid: null, StartTimeUtcTicks: null, Label: candidate.Name, IsPinned: false));
                    continue;
                }

                foreach (var instance in candidate.Instances)
                {
                    var label = $"pid:{instance.Pid.ToString(CultureInfo.InvariantCulture)}";
                    targets.Add(new AppTargetDto(appId, instance.Name, instance.Path ?? candidate.Path, instance.Pid, StartTimeUtcTicks: null, label, IsPinned: true));
                }
            }

            return targets;
        }
    }

    /// <summary>已选应用数。</summary>
    public int SelectedCount => _selectedOrder.Count;

    /// <summary>是否已选择至少一个应用。</summary>
    public bool HasSelection => _selectedOrder.Count > 0;

    /// <summary>是否可确认（至少选择一个应用）。</summary>
    public bool CanConfirm => _selectedOrder.Count > 0;

    /// <summary>选择摘要（供对话框底部展示）。</summary>
    public string SelectionSummary => _selectedOrder.Count == 0
        ? "尚未选择应用"
        : string.Create(CultureInfo.InvariantCulture, $"已选 {_selectedOrder.Count} 个应用");

    /// <summary>
    /// 过滤说明：开启「仅前台窗口」或关闭「含后台应用」时，说明这是按“是否有可见顶层窗口”的近似过滤
    /// （最小化或后台但保留窗口的应用仍算有窗口；不读取窗口标题与前台焦点状态）。
    /// </summary>
    public string? FilterNote => OnlyWithWindow || !IncludeBackground
        ? "「仅前台窗口 / 不含后台」按平台目录的「是否有可见顶层窗口」过滤：最小化或后台运行但保留窗口的应用仍视为有窗口（不读取窗口标题与前台焦点）。"
        : null;

    /// <summary>是否正在加载候选列表。</summary>
    public bool IsLoading
    {
        get => _isLoading;
        private set => SetProperty(ref _isLoading, value);
    }

    /// <summary>平台进程目录是否可用（不可用时 <see cref="UnavailableReason"/> 给出原因）。</summary>
    public bool IsAvailable
    {
        get => _isAvailable;
        private set => SetProperty(ref _isAvailable, value);
    }

    /// <summary>目录不可用原因（可用时为 <c>null</c>）。</summary>
    public string? UnavailableReason
    {
        get => _unavailableReason;
        private set => SetProperty(ref _unavailableReason, value);
    }

    /// <summary>最近一次加载 / 校验结果（可读文本）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>刷新候选列表（按当前 <see cref="Search"/>、<see cref="IncludeSystem"/> 与 <see cref="OnlyWithWindow"/> 查询）。</summary>
    public AsyncCommand RefreshCommand { get; }

    /// <summary>按当前搜索词查询候选列表。</summary>
    public AsyncCommand SearchCommand { get; }

    /// <summary>清空已选应用。</summary>
    public RelayCommand ClearCommand { get; }

    /// <summary>确认选择：至少选一个应用时触发 <see cref="Confirmed"/>，否则给出可读失败提示。</summary>
    public RelayCommand ConfirmCommand { get; }

    /// <summary>切换候选条目的勾选态（参数为 <see cref="AppCandidateVm"/>）。</summary>
    public RelayCommand<AppCandidateVm> ToggleSelectCommand { get; }

    /// <summary>
    /// 仅选该应用（清空其他选择后选中参数应用）：选择器按应用粒度（AppId）选择，窗口/发布者/提升态
    /// 仅作候选展示与「仅前台窗口」过滤；不细分“只选有窗口的实例”。
    /// </summary>
    public RelayCommand<AppCandidateVm> SelectWindowCommand { get; }

    /// <summary>重置选择器为初始状态（对话框每次打开前调用）。</summary>
    public void Reset()
    {
        _selected.Clear();
        _selectedOrder.Clear();
        _known.Clear();
        _loaded.Clear();
        Search = string.Empty;
        ExcludeText = string.Empty;
        IncludeBackground = true;
        IncludeSystem = false;
        OnlyWithWindow = false;
        IncludeChildren = false;
        IncludeFutureInstances = true;
        IsAvailable = true;
        UnavailableReason = null;
        Apps = [];
        RaiseSelectionChanged();
        StatusText = "加载应用列表中…";
    }

    /// <summary>
    /// 加载运行中应用候选（经 <see cref="ListCapturableAppsUseCase"/>；不直接读进程表）。
    /// 勾选集合跨搜索/刷新保留；目录不可用时返回可读提示与空列表而非失败。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        if (_list is null)
        {
            StatusText = "失败：当前宿主未接入应用候选用例。";
            return;
        }

        if (IsLoading)
        {
            return;
        }

        IsLoading = true;
        try
        {
            var result = await _list.ExecuteAsync(new ListCapturableAppsQuery(Search, IncludeSystem, OnlyWithWindow), ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：加载应用列表：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            var list = result.Value;
            IsAvailable = list.Available;
            UnavailableReason = list.UnavailableReason;
            _loaded.Clear();
            foreach (var item in list.Items)
            {
                _known[item.AppId] = item;
                _loaded.Add((item, IsSystemPath(item.Path)));
            }

            Apps = BuildVisibleApps();
            RaiseSelectionChanged();
            if (!list.Available)
            {
                StatusText = $"应用候选不可用：{list.UnavailableReason ?? "当前平台不支持"}";
                return;
            }

            UpdateLoadedStatus();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：加载应用列表：{ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>切换候选条目的勾选态（保留其在已选顺序中的位置）。</summary>
    /// <param name="candidate">候选条目。</param>
    public void ToggleSelect(AppCandidateVm candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        if (_selected.Add(candidate.AppId))
        {
            _selectedOrder.Add(candidate.AppId);
            candidate.IsSelected = true;
        }
        else
        {
            _selected.Remove(candidate.AppId);
            _selectedOrder.Remove(candidate.AppId);
            candidate.IsSelected = false;
        }

        RaiseSelectionChanged();
        StatusText = SelectionSummary;
    }

    /// <summary>仅选该应用：同步可见条目的勾选态，其他已选应用全部取消。</summary>
    /// <param name="candidate">要唯一选中的应用。</param>
    public void SelectOnly(AppCandidateVm candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var visible = candidate.AppId;
        foreach (var app in Apps)
        {
            app.IsSelected = string.Equals(app.AppId, visible, StringComparison.Ordinal);
        }

        _selected.Clear();
        _selectedOrder.Clear();
        _selected.Add(visible);
        _selectedOrder.Add(visible);
        candidate.IsSelected = true;
        RaiseSelectionChanged();
        StatusText = SelectionSummary;
    }

    /// <summary>清空已选应用（不影响当前可见候选与过滤选项）。</summary>
    public void Clear()
    {
        if (_selectedOrder.Count == 0 && _selected.Count == 0)
        {
            return;
        }

        _selected.Clear();
        _selectedOrder.Clear();
        foreach (var app in Apps)
        {
            app.IsSelected = false;
        }

        RaiseSelectionChanged();
        StatusText = SelectionSummary;
    }

    /// <summary>
    /// 校验并生成 <see cref="AppCaptureSelection"/>：无已选应用、所选应用已无运行实例、
    /// 或排除列表与已选应用 AppId 冲突时返回 <c>false</c> 并写入可读原因。
    /// </summary>
    /// <param name="selection">成功时为生成的选择；失败时为 <c>null</c>。</param>
    public bool TryConfirm(out AppCaptureSelection? selection)
    {
        selection = null;
        if (_selectedOrder.Count == 0)
        {
            StatusText = "失败：请至少选择一个应用。";
            return false;
        }

        var appIds = new List<string>(_selectedOrder.Count);
        var selectors = new List<string>();
        foreach (var appId in _selectedOrder)
        {
            if (!_known.TryGetValue(appId, out var candidate))
            {
                continue;
            }

            if (IncludeFutureInstances)
            {
                appIds.Add(appId);
                continue;
            }

            foreach (var instance in candidate.Instances)
            {
                selectors.Add($"pid:{instance.Pid.ToString(CultureInfo.InvariantCulture)}");
            }
        }

        if (appIds.Count == 0 && selectors.Count == 0)
        {
            StatusText = "失败：所选应用已不在运行中，请刷新后重试。";
            return false;
        }

        var excludeAppIds = new List<string>();
        var excludeSelectors = new List<string>();
        foreach (var token in ParseExcludeTokens(ExcludeText))
        {
            if (_known.TryGetValue(token, out var excluded))
            {
                if (_selectedOrder.Contains(token, StringComparer.Ordinal))
                {
                    StatusText = $"失败：排除列表与已选应用冲突（{excluded.Name}），请取消勾选或从排除列表移除。";
                    return false;
                }

                excludeAppIds.Add(token);
                continue;
            }

            excludeSelectors.Add(token);
        }

        selection = new AppCaptureSelection(
            Selectors: selectors.Count == 0 ? null : selectors,
            AppIds: appIds.Count == 0 ? null : appIds,
            ExcludeSelectors: excludeSelectors.Count == 0 ? null : excludeSelectors,
            ExcludeAppIds: excludeAppIds.Count == 0 ? null : excludeAppIds,
            IncludeChildren: IncludeChildren);
        StatusText = SelectionSummary;
        return true;
    }

    /// <summary>确认选择：校验通过则触发 <see cref="Confirmed"/> 事件（事件订阅者负责应用与关闭对话框）。</summary>
    public void Confirm()
    {
        if (!TryConfirm(out var selection))
        {
            return;
        }

        Confirmed?.Invoke(this, selection!);
    }

    /// <summary>解析排除列表文本为去重后的词条（逗号 / 分号 / 换行分隔）。</summary>
    /// <param name="text">排除列表原文。</param>
    internal static List<string> ParseExcludeTokens(string? text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return tokens;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in text.Split(ExcludeSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (seen.Add(part))
            {
                tokens.Add(part);
            }
        }

        return tokens;
    }

    /// <summary>路径是否位于系统目录（仅用于展示“系统”标签，过滤由用例按 IncludeSystem 负责）。</summary>
    internal static bool IsSystemPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windows))
        {
            return false;
        }

        var normalized = path!.Replace('/', '\\');
        var prefix = windows.TrimEnd('\\') + "\\";
        return normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>按当前“含后台应用”本地选项把最近一次查询结果投影为可见候选（勾选态以 AppId 集合为准）。</summary>
    private List<AppCandidateVm> BuildVisibleApps()
    {
        var visible = new List<AppCandidateVm>(_loaded.Count);
        foreach (var (item, isSystem) in _loaded)
        {
            if (!IncludeBackground && !item.HasWindow)
            {
                continue;
            }

            visible.Add(new AppCandidateVm(item, isSystem)
            {
                IsSelected = _selected.Contains(item.AppId),
            });
        }

        return visible;
    }

    /// <summary>按当前可见候选数刷新“共 N 个应用”状态文本（目录不可用时保留不可用提示）。</summary>
    private void UpdateLoadedStatus()
    {
        if (!IsAvailable)
        {
            return;
        }

        StatusText = Apps.Count == 0
            ? "没有匹配的运行中应用。"
            : string.Create(CultureInfo.InvariantCulture, $"共 {Apps.Count} 个应用，已选 {_selectedOrder.Count} 个。");
    }

    private void RaiseSelectionChanged()
    {
        OnPropertyChanged(nameof(SelectedAppIds));
        OnPropertyChanged(nameof(SelectedTargets));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(CanConfirm));
        OnPropertyChanged(nameof(SelectionSummary));
    }
}

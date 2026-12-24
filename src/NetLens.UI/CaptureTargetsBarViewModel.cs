namespace NetLens.UI;

using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 目标条上的应用 chip（按 AppId 聚合）：固定实例目标合并展示 PID 列表，身份目标标注“含未来实例”。
/// 实例数只统计固定实例 PID；身份目标覆盖全部已运行与未来新实例，因此 <see cref="InstanceCount"/> 为 0。
/// </summary>
/// <param name="AppId">应用身份（由 <c>AppIdentityFactory</c> 唯一生成）。</param>
/// <param name="Name">展示名（目标进程名 → 路径文件名 → 选择器原文 → AppId）。</param>
/// <param name="Pids">该应用包含的固定实例 PID（升序去重；身份目标为空数组）。</param>
/// <param name="IsPinned">是否全部为固定进程实例目标；<c>false</c> 表示按身份匹配（含未来新实例）。</param>
/// <param name="Targets">聚合到该 chip 的原始目标 DTO（移除/重算选择时保留固定实例与身份语义）。</param>
public sealed record AppChipVm(
    string AppId,
    string Name,
    IReadOnlyList<int> Pids,
    bool IsPinned,
    IReadOnlyList<AppTargetDto> Targets)
{
    /// <summary>固定实例数（多开同一个应用时按 PID 计数；身份目标为 0）。</summary>
    public int InstanceCount => Pids.Count;

    /// <summary>是否按应用身份匹配（自动包含未来新实例）。</summary>
    public bool IncludesFutureInstances => !IsPinned;
}

/// <summary>
/// 抓包目标条视图模型（§21.7.2 / §21.8）：把当前生效的应用抓包范围投影为 chips（名称 / 实例数 / 移除）、
/// 包含子进程开关、归属统计与警告。更新目标走 <see cref="UpdateCaptureTargetsUseCase"/> 热更新，
/// 不重启抓包、不改变已有包与序号；抓包中移除目标与添加目标都只原子替换后续判定范围。
/// 只读投影依赖应用事件总线（<see cref="CaptureScopeChanged"/> / <see cref="CaptureStateChanged"/>），不直接访问服务或进程表。
/// </summary>
public sealed class CaptureTargetsBarViewModel : ObservableObject
{
    /// <summary>未归属率警告阈值（§21.9.1：持续高于 10% 时提示检查抓包路径或权限）。</summary>
    internal const double UnattributedWarnRatio = 0.10;

    private readonly UpdateCaptureTargetsUseCase? _updateTargets;
    private readonly GetAppCaptureSummaryUseCase? _summary;
    private readonly ListCapturableAppsUseCase? _capturableApps;
    private Func<CancellationToken, Task<AppCaptureSelection?>>? _pickApps;
    private Action? _openDiagnostics;
    private IReadOnlyList<AppChipVm> _chips = [];
    private CaptureScopeDto? _scope;
    private long? _sessionId;
    private bool _isActive;
    private bool _includeChildren;
    private bool _isUpdating;
    private AttributionStatsDto? _stats;
    private string? _warning;
    private string _statusText = "未在按应用抓包：启动后在此显示目标条。";

    /// <summary>构造目标条视图模型。</summary>
    /// <param name="updateTargets">会话中目标热更新用例（可空；缺失时更新返回可读失败提示）。</param>
    /// <param name="summary">应用抓包汇总用例（归属统计与提示；可空表示不展示统计）。</param>
    /// <param name="events">应用事件总线（可空；订阅范围变更与抓包状态变化即时刷新）。</param>
    /// <param name="pickApps">应用选择器打开委托（可空；宿主以 <see cref="AttachPicker"/> 注入，返回 <c>null</c> 表示取消）。</param>
    /// <param name="openDiagnostics">归属诊断页打开委托（可空；宿主以 <see cref="AttachDiagnosticsOpener"/> 注入）。</param>
    /// <param name="capturableApps">应用候选查询用例（可空；缺失时「含未来实例」关闭操作返回可读失败提示）。</param>
    public CaptureTargetsBarViewModel(
        UpdateCaptureTargetsUseCase? updateTargets = null,
        GetAppCaptureSummaryUseCase? summary = null,
        IAppEventBus? events = null,
        Func<CancellationToken, Task<AppCaptureSelection?>>? pickApps = null,
        Action? openDiagnostics = null,
        ListCapturableAppsUseCase? capturableApps = null)
    {
        _updateTargets = updateTargets;
        _summary = summary;
        _capturableApps = capturableApps;
        _pickApps = pickApps;
        _openDiagnostics = openDiagnostics;
        ToggleChildrenCommand = new AsyncCommand(ToggleChildrenAsync);
        ToggleFutureInstancesCommand = new AsyncCommand(ToggleFutureInstancesAsync);
        PickAppsCommand = new AsyncCommand(PickAppsAsync);
        OpenAttributionDiagnosticsCommand = new RelayCommand(OpenAttributionDiagnostics);
        if (events is not null)
        {
            // 范围变更（启动时初始范围 / 会话中热更新）与抓包起止都经事件总线投影到目标条。
            events.Subscribe<CaptureScopeChanged>((change, _) => OnScopeChanged(change));
            events.Subscribe<CaptureStateChanged>((change, _) => OnCaptureStateChanged(change));
        }
    }

    /// <summary>当前生效范围按 AppId 聚合后的 chips（顺序与范围目标顺序一致）。</summary>
    public IReadOnlyList<AppChipVm> Chips
    {
        get => _chips;
        private set
        {
            if (SetProperty(ref _chips, value))
            {
                OnPropertyChanged(nameof(HasChips));
                OnPropertyChanged(nameof(IncludeFutureInstances));
                OnPropertyChanged(nameof(FutureInstancesToggleText));
            }
        }
    }

    /// <summary>是否存在目标 chip。</summary>
    public bool HasChips => Chips.Count > 0;

    /// <summary>当前是否存在按应用抓包会话（范围已建立且抓包未结束）。</summary>
    public bool IsActive
    {
        get => _isActive;
        private set => SetProperty(ref _isActive, value);
    }

    /// <summary>当前活动会话 ID（未在按应用抓包时为 <c>null</c>）。</summary>
    public long? SessionId
    {
        get => _sessionId;
        private set => SetProperty(ref _sessionId, value);
    }

    /// <summary>当前范围是否包含目标进程的子进程树。</summary>
    public bool IncludeChildren
    {
        get => _includeChildren;
        private set => SetProperty(ref _includeChildren, value);
    }

    /// <summary>当前范围是否含按身份匹配的目标（即包含未来新实例）。</summary>
    public bool IncludeFutureInstances => Chips.Any(chip => chip.IncludesFutureInstances);

    /// <summary>「含未来实例」开关展示文本（目标条右侧 chip）。</summary>
    public string FutureInstancesToggleText => IncludeFutureInstances ? "含未来实例：开" : "含未来实例：关";

    /// <summary>最近一次归属统计快照（未刷新或会话切换后为 <c>null</c>）。</summary>
    public AttributionStatsDto? Stats
    {
        get => _stats;
        private set
        {
            if (SetProperty(ref _stats, value))
            {
                OnPropertyChanged(nameof(AttributionSummaryText));
            }
        }
    }

    /// <summary>目标条警告（未归属率偏高 / 汇总提示 / 统计读取失败）；无警告为 <c>null</c>。</summary>
    public string? Warning
    {
        get => _warning;
        private set
        {
            if (SetProperty(ref _warning, value))
            {
                OnPropertyChanged(nameof(HasWarning));
            }
        }
    }

    /// <summary>是否存在警告。</summary>
    public bool HasWarning => !string.IsNullOrEmpty(Warning);

    /// <summary>目标更新是否正在进行（提交期间禁用移除/开关操作）。</summary>
    public bool IsUpdating
    {
        get => _isUpdating;
        private set => SetProperty(ref _isUpdating, value);
    }

    /// <summary>目标条最近一次操作结果（成功摘要或可读失败原因）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>归属统计展示文本（无数据时为等待提示）。</summary>
    public string AttributionSummaryText => Stats is { } stats
        ? string.Create(
            CultureInfo.InvariantCulture,
            $"归属 {stats.AttributedPackets}/{stats.PacketCount} 包 · 高置信 {stats.HighConfidencePackets} · 推断 {stats.InferredConfidencePackets} · 未归属 {stats.UnattributedPackets}（{stats.UnattributedRatio:P0}）")
        : "归属统计：等待抓包数据";

    /// <summary>切换包含子进程开关（保留目标与排除项，原子替换后续判定范围）。</summary>
    public AsyncCommand ToggleChildrenCommand { get; }

    /// <summary>切换「含未来实例」全局开关：关闭把身份目标固定为当前运行实例，开启把固定实例还原为应用身份。</summary>
    public AsyncCommand ToggleFutureInstancesCommand { get; }

    /// <summary>打开应用选择器重新选择目标集合（选择结果整体原子替换目标 / 排除项 / 子进程开关）。</summary>
    public AsyncCommand PickAppsCommand { get; }

    /// <summary>打开归属诊断页（查看组件可用性 / 过滤计数 / 未归属率 / 流归属表 / 建议）。</summary>
    public RelayCommand OpenAttributionDiagnosticsCommand { get; }

    /// <summary>
    /// 注入应用选择器打开委托（由桌面主窗口接线到 <see cref="AppPickerViewModel"/> 对话框；
    /// 返回 <c>null</c> 表示用户取消，不修改当前目标）。
    /// </summary>
    /// <param name="pickApps">选择器委托；<c>null</c> 表示卸载选择器。</param>
    public void AttachPicker(Func<CancellationToken, Task<AppCaptureSelection?>>? pickApps) => _pickApps = pickApps;

    /// <summary>
    /// 注入归属诊断页打开委托（由桌面主窗口接线到导航到 <see cref="ShellPage.Diag"/>；<c>null</c> 表示卸载）。
    /// </summary>
    /// <param name="openDiagnostics">打开委托；<c>null</c> 表示卸载。</param>
    public void AttachDiagnosticsOpener(Action? openDiagnostics) => _openDiagnostics = openDiagnostics;

    /// <summary>
    /// 打开归属诊断页：经宿主注入的委托导航；未注入时只写可读失败提示（不抛异常、不改变目标条状态）。
    /// </summary>
    public void OpenAttributionDiagnostics()
    {
        if (_openDiagnostics is null)
        {
            StatusText = "失败：当前宿主未接入归属诊断页。";
            return;
        }

        try
        {
            _openDiagnostics();
            StatusText = "已打开归属诊断页。";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：打开归属诊断页异常：{ex.Message}";
        }
    }

    /// <summary>
    /// 打开应用选择器并应用结果：仅按应用抓包进行中可执行；取消时不改变当前范围；
    /// 确认后经 <see cref="UpdateCaptureTargetsUseCase"/> 整体热更新目标集合（不中断抓包、不改已有包与序号）。
    /// </summary>
    public async Task PickAppsAsync()
    {
        if (!IsActive || _scope is null)
        {
            StatusText = "失败：当前没有进行中的按应用抓包会话，无法选择目标。";
            return;
        }

        if (IsUpdating)
        {
            StatusText = "目标更新进行中，请稍候。";
            return;
        }

        if (_pickApps is null)
        {
            StatusText = "失败：当前宿主未接入应用选择器。";
            return;
        }

        AppCaptureSelection? selection;
        try
        {
            selection = await _pickApps(CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：应用选择器异常：{ex.Message}";
            return;
        }

        if (selection is null)
        {
            StatusText = "已取消选择：目标未变更。";
            return;
        }

        await ApplySelectionAsync(selection).ConfigureAwait(true);
    }

    /// <summary>应用外部选定的选择（应用选择器 / 批量替换）：整体原子替换目标集合、排除项与子进程开关。</summary>
    /// <param name="selection">新的包含/排除选择。</param>
    public Task ApplySelectionAsync(AppCaptureSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);
        return SubmitUpdateAsync(selection, "已应用选择");
    }

    /// <summary>
    /// 从当前有效范围移除指定应用（按 AppId 匹配整组目标）。
    /// 至少保留一个目标：移除最后一个目标不会静默退化为全量抓包，需显式停止抓包。
    /// </summary>
    /// <param name="appId">要移除的应用 AppId。</param>
    public async Task RemoveAppAsync(string appId)
    {
        var trimmed = appId?.Trim() ?? string.Empty;
        if (trimmed.Length == 0)
        {
            StatusText = "失败：应用 ID 不能为空，无法移除目标。";
            return;
        }

        if (!IsActive || _scope is null)
        {
            StatusText = "失败：当前没有进行中的按应用抓包会话，无法移除目标。";
            return;
        }

        var remaining = new List<AppTargetDto>(_scope.Targets.Count);
        var removed = false;
        foreach (var target in _scope.Targets)
        {
            if (string.Equals(target.AppId, trimmed, StringComparison.Ordinal))
            {
                removed = true;
                continue;
            }

            remaining.Add(target);
        }

        if (!removed)
        {
            StatusText = $"失败：目标列表中不存在应用 {trimmed}。";
            return;
        }

        if (remaining.Count == 0)
        {
            // §21.7.2：清空目标不等同于全量模式，也不静默结束会话；明确拒绝并提示使用「停止」。
            StatusText = "失败：至少保留一个抓包目标；如需停止请点击「停止」（清空目标不会退化为全量抓包）。";
            return;
        }

        var name = Chips.FirstOrDefault(chip => string.Equals(chip.AppId, trimmed, StringComparison.Ordinal))?.Name ?? trimmed;
        await SubmitUpdateAsync(BuildSelection(remaining, _scope.Excludes, _scope.IncludeChildren), $"已移除目标「{name}」").ConfigureAwait(true);
    }

    /// <summary>
    /// 把运行中的应用实例（PID）追加为固定实例目标：保留现有目标 / 排除项 / 子进程开关，
    /// 原子替换后续判定范围（不重启抓包、不改变已有包与序号）。
    /// </summary>
    /// <param name="pid">运行中应用 PID（须为正整数且未在目标中）。</param>
    public async Task AddAppAsync(int pid)
    {
        if (pid <= 0)
        {
            StatusText = $"失败：PID 非法：{pid.ToString(CultureInfo.InvariantCulture)}。";
            return;
        }

        if (!IsActive || _scope is null)
        {
            StatusText = "失败：当前没有进行中的按应用抓包会话，无法添加目标。";
            return;
        }

        if (_scope.Targets.Any(target => target.IsPinned && target.Pid == pid))
        {
            StatusText = string.Create(CultureInfo.InvariantCulture, $"目标已包含 PID {pid}，无需重复添加。");
            return;
        }

        var selector = $"pid:{pid.ToString(CultureInfo.InvariantCulture)}";
        await SubmitUpdateAsync(BuildSelection(_scope.Targets, _scope.Excludes, _scope.IncludeChildren, selector), $"已添加目标（PID {pid.ToString(CultureInfo.InvariantCulture)}）").ConfigureAwait(true);
    }

    /// <summary>切换包含子进程开关（保留目标与排除项，原子替换后续判定范围）。</summary>
    public async Task ToggleChildrenAsync()
    {
        if (!IsActive || _scope is null)
        {
            StatusText = "失败：当前没有进行中的按应用抓包会话，无法切换包含子进程。";
            return;
        }

        var next = !_scope.IncludeChildren;
        var prefix = next ? "已开启包含子进程" : "已关闭包含子进程";
        await SubmitUpdateAsync(BuildSelection(_scope.Targets, _scope.Excludes, next), prefix).ConfigureAwait(true);
    }

    /// <summary>
    /// 切换「含未来实例」全局开关（§21.7.2）：关闭时把身份目标固定为当前运行实例（保留已有固定实例 / 排除项 / 子进程开关），
    /// 开启时把固定实例目标还原为应用身份（同 AppId 多实例合并）。任一身份目标当前没有运行实例时整体拒绝，不改变范围。
    /// </summary>
    public async Task ToggleFutureInstancesAsync()
    {
        if (!IsActive || _scope is null)
        {
            StatusText = "失败：当前没有进行中的按应用抓包会话，无法切换含未来实例。";
            return;
        }

        if (IsUpdating)
        {
            StatusText = "目标更新进行中，请稍候。";
            return;
        }

        if (IncludeFutureInstances)
        {
            await PinIdentityTargetsAsync().ConfigureAwait(true);
            return;
        }

        // 关闭 → 开启：固定实例还原为身份目标（同 AppId 的多个实例合并为一个身份目标）。
        var targets = new List<AppTargetDto>(_scope.Targets.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var target in _scope.Targets)
        {
            var identity = target.IsPinned
                ? target with { Pid = null, StartTimeUtcTicks = null, IsPinned = false }
                : target;
            if (seen.Add(identity.AppId))
            {
                targets.Add(identity);
            }
        }

        await SubmitUpdateAsync(BuildSelection(targets, _scope.Excludes, _scope.IncludeChildren), "已开启含未来实例").ConfigureAwait(true);
    }

    /// <summary>开启 → 关闭：按当前进程目录把身份目标固定为运行实例；无实例或目录不可用时整体拒绝。</summary>
    private async Task PinIdentityTargetsAsync()
    {
        var scope = _scope;
        if (scope is null)
        {
            StatusText = "失败：当前没有进行中的按应用抓包会话，无法切换含未来实例。";
            return;
        }

        if (_capturableApps is null)
        {
            StatusText = "失败：当前宿主未接入应用目录，无法把身份目标固定为当前实例。";
            return;
        }

        Result<AppCandidateListDto> listing;
        try
        {
            listing = await _capturableApps.ExecuteAsync(new ListCapturableAppsQuery(IncludeSystem: true), CancellationToken.None).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取运行实例异常：{ex.Message}";
            return;
        }

        if (!listing.IsSuccess || listing.Value is null)
        {
            StatusText = $"失败：读取运行实例：{listing.Error?.Message ?? "未知错误"}";
            return;
        }

        var instances = new Dictionary<string, IReadOnlyList<AppCandidateInstanceDto>>(StringComparer.Ordinal);
        foreach (var candidate in listing.Value.Items)
        {
            instances[candidate.AppId] = candidate.Instances;
        }

        var targets = new List<AppTargetDto>(scope.Targets.Count);
        foreach (var target in scope.Targets)
        {
            if (target.IsPinned)
            {
                targets.Add(target);
                continue;
            }

            if (!instances.TryGetValue(target.AppId, out var running) || running.Count == 0)
            {
                StatusText = $"失败：应用「{DisplayNameOf(target)}」当前没有运行实例，无法固定为当前实例（可保持含未来实例或移除该目标）。";
                return;
            }

            foreach (var instance in running)
            {
                targets.Add(target with { Pid = instance.Pid, StartTimeUtcTicks = null, IsPinned = true });
            }
        }

        await SubmitUpdateAsync(BuildSelection(targets, scope.Excludes, scope.IncludeChildren), "已关闭含未来实例").ConfigureAwait(true);
    }

    /// <summary>
    /// 刷新当前会话的归属统计与警告（由界面轮询调用；未在按应用抓包或宿主未接入汇总用例时为空操作）。
    /// 读取失败或会话切换期间不覆盖新会话数据，只写入可读警告。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RefreshStatsAsync(CancellationToken ct = default)
    {
        if (!IsActive || SessionId is not { } sessionId || _summary is null)
        {
            return;
        }

        try
        {
            var result = await _summary.ExecuteAsync(new GetAppCaptureSummaryQuery(sessionId), ct).ConfigureAwait(true);

            // 读取期间会话已切换/已结束：丢弃过期统计，避免旧会话数据覆盖新会话目标条。
            if (!IsActive || SessionId != sessionId)
            {
                return;
            }

            if (!result.IsSuccess || result.Value is null)
            {
                Warning = $"归属统计不可用：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            Stats = result.Value.Stats;
            Warning = ComposeWarning(result.Value.Stats, result.Value.Warnings);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Warning = $"归属统计不可用：{ex.Message}";
        }
    }

    /// <summary>组合归属统计警告：未归属率超阈值与汇总提示按顺序拼接；无警告返回 <c>null</c>。</summary>
    /// <param name="stats">会话归属统计。</param>
    /// <param name="warnings">汇总用例给出的只读提示。</param>
    internal static string? ComposeWarning(AttributionStatsDto stats, IReadOnlyList<string> warnings)
    {
        ArgumentNullException.ThrowIfNull(stats);
        var parts = new List<string>();
        if (stats.PacketCount > 0 && stats.UnattributedRatio > UnattributedWarnRatio)
        {
            parts.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"未归属率偏高 {stats.UnattributedRatio:P0}（{stats.UnattributedPackets}/{stats.PacketCount} 包），建议检查抓包路径或权限"));
        }

        if (warnings is { Count: > 0 })
        {
            foreach (var warning in warnings)
            {
                if (!string.IsNullOrWhiteSpace(warning))
                {
                    parts.Add(warning);
                }
            }
        }

        return parts.Count == 0 ? null : string.Join("；", parts);
    }

    private async Task SubmitUpdateAsync(AppCaptureSelection selection, string successPrefix)
    {
        if (!IsActive || SessionId is not { } sessionId || _scope is null)
        {
            StatusText = "失败：当前没有进行中的按应用抓包会话，无法更新目标。";
            return;
        }

        if (_updateTargets is null)
        {
            StatusText = "失败：当前宿主未接入目标热更新用例。";
            return;
        }

        if (IsUpdating)
        {
            StatusText = "目标更新进行中，请稍候。";
            return;
        }

        IsUpdating = true;
        try
        {
            var result = await _updateTargets.ExecuteAsync(
                new UpdateCaptureTargetsCommand(
                    SessionId: sessionId,
                    Selectors: selection.Selectors,
                    AppIds: selection.AppIds,
                    ExcludeSelectors: selection.ExcludeSelectors,
                    ExcludeAppIds: selection.ExcludeAppIds,
                    IncludeChildren: selection.IncludeChildren),
                CancellationToken.None).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：更新目标：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            var scope = result.Value.Scope;
            ApplyScope(sessionId, scope);
            StatusText = $"{successPrefix}：{scope.Targets.Count} 个目标，含子进程 {(scope.IncludeChildren ? "是" : "否")}（已有包与序号不变）";
        }
        finally
        {
            IsUpdating = false;
        }
    }

    private ValueTask OnScopeChanged(CaptureScopeChanged change)
    {
        // 只接受当前会话（或尚未建立会话时的首个范围）；旧会话的迟到事件不覆盖新会话目标条。
        if (IsActive && SessionId is { } current && current != change.SessionId)
        {
            return ValueTask.CompletedTask;
        }

        ApplyScope(change.SessionId, ToScopeDto(change.Scope));
        if (!IsUpdating)
        {
            // 非本视图模型发起的范围变更（启动初始范围 / 其他入口热更新）也给出可读同步提示。
            StatusText = $"目标已同步：{change.Scope.Targets.Count} 个目标。";
        }

        return ValueTask.CompletedTask;
    }

    private ValueTask OnCaptureStateChanged(CaptureStateChanged change)
    {
        if (change.Capturing)
        {
            // 启动事件先到：只登记会话，等待随后到达的 CaptureScopeChanged 填充目标。
            if (SessionId is null)
            {
                SessionId = change.SessionId;
            }

            return ValueTask.CompletedTask;
        }

        if (SessionId == change.SessionId)
        {
            Reset();
        }

        return ValueTask.CompletedTask;
    }

    private void ApplyScope(long sessionId, CaptureScopeDto scope)
    {
        if (SessionId != sessionId)
        {
            // 会话切换：旧统计/警告立即失效，避免串会话展示。
            SessionId = sessionId;
            Stats = null;
            Warning = null;
        }

        IsActive = true;
        _scope = scope;
        IncludeChildren = scope.IncludeChildren;
        Chips = BuildChips(scope.Targets);
    }

    private void Reset()
    {
        var wasActive = IsActive;
        SessionId = null;
        IsActive = false;
        _scope = null;
        IncludeChildren = false;
        Chips = [];
        Stats = null;
        Warning = null;
        if (wasActive)
        {
            StatusText = "抓包已结束：目标条已清空。";
        }
    }

    /// <summary>按 AppId 聚合目标：多个固定实例合并为一个 chip；身份目标单独标记含未来实例。</summary>
    private static List<AppChipVm> BuildChips(IReadOnlyList<AppTargetDto> targets)
    {
        if (targets.Count == 0)
        {
            return [];
        }

        var groups = new Dictionary<string, List<AppTargetDto>>(StringComparer.Ordinal);
        var order = new List<string>(targets.Count);
        foreach (var target in targets)
        {
            if (!groups.TryGetValue(target.AppId, out var list))
            {
                list = [];
                groups[target.AppId] = list;
                order.Add(target.AppId);
            }

            list.Add(target);
        }

        var chips = new List<AppChipVm>(order.Count);
        foreach (var appId in order)
        {
            var group = groups[appId];
            var identity = group.Any(target => !target.IsPinned);
            var pids = group
                .Where(target => target.Pid.HasValue)
                .Select(target => target.Pid!.Value)
                .Distinct()
                .OrderBy(pid => pid)
                .ToArray();
            var name = group
                .Select(DisplayNameOf)
                .FirstOrDefault(text => !string.IsNullOrWhiteSpace(text)) ?? appId;
            chips.Add(new AppChipVm(appId, name, pids, IsPinned: !identity, group));
        }

        return chips;
    }

    /// <summary>目标展示名：进程名 → 路径文件名 → 选择器原文 → PID → AppId。</summary>
    private static string DisplayNameOf(AppTargetDto target)
    {
        if (!string.IsNullOrWhiteSpace(target.Name))
        {
            return target.Name!;
        }

        if (!string.IsNullOrWhiteSpace(target.Path))
        {
            var fileName = Path.GetFileName(target.Path);
            if (!string.IsNullOrWhiteSpace(fileName))
            {
                return fileName;
            }
        }

        if (!string.IsNullOrWhiteSpace(target.Label))
        {
            return target.Label!;
        }

        return target.Pid is { } pid
            ? $"pid:{pid.ToString(CultureInfo.InvariantCulture)}"
            : target.AppId;
    }

    /// <summary>
    /// 由当前目标/排除项重建热更新选择：固定实例目标用 <c>pid:&lt;PID&gt;</c> 选择器（保持实例语义），
    /// 身份目标用 AppId（保持“含未来新实例”语义）；排除项同样保留，排除优先语义不变。
    /// </summary>
    private static AppCaptureSelection BuildSelection(
        IReadOnlyList<AppTargetDto> targets,
        IReadOnlyList<AppTargetDto> excludes,
        bool includeChildren,
        string? addSelector = null)
    {
        var selectors = new List<string>();
        var appIds = new List<string>();
        if (!string.IsNullOrWhiteSpace(addSelector))
        {
            selectors.Add(addSelector!);
        }

        foreach (var target in targets)
        {
            AddTargetSelection(target, selectors, appIds);
        }

        var excludeSelectors = new List<string>();
        var excludeAppIds = new List<string>();
        foreach (var exclude in excludes)
        {
            AddTargetSelection(exclude, excludeSelectors, excludeAppIds);
        }

        return new AppCaptureSelection(
            Selectors: selectors.Count == 0 ? null : selectors,
            AppIds: appIds.Count == 0 ? null : appIds,
            ExcludeSelectors: excludeSelectors.Count == 0 ? null : excludeSelectors,
            ExcludeAppIds: excludeAppIds.Count == 0 ? null : excludeAppIds,
            IncludeChildren: includeChildren);
    }

    private static void AddTargetSelection(AppTargetDto target, List<string> selectors, List<string> appIds)
    {
        if (target.IsPinned && target.Pid is { } pid)
        {
            selectors.Add($"pid:{pid.ToString(CultureInfo.InvariantCulture)}");
            return;
        }

        appIds.Add(target.AppId);
    }

    /// <summary>把内核范围模型映射为 DTO（与 <c>AppCaptureMapper</c> 口径一致；目标条只读消费）。</summary>
    private static CaptureScopeDto ToScopeDto(AppCaptureScope scope)
    {
        var targets = new List<AppTargetDto>(scope.Targets.Count);
        foreach (var target in scope.Targets)
        {
            targets.Add(ToTargetDto(target));
        }

        var excludes = new List<AppTargetDto>(scope.Excludes?.Count ?? 0);
        if (scope.Excludes is { Count: > 0 } sourceExcludes)
        {
            foreach (var exclude in sourceExcludes)
            {
                excludes.Add(ToTargetDto(exclude));
            }
        }

        return new CaptureScopeDto(targets, excludes, scope.IncludeChildren);
    }

    private static AppTargetDto ToTargetDto(AppCaptureTarget target) =>
        new(target.AppId, target.Name, target.Path, target.Pid, target.StartTimeUtcTicks, target.Label, target.IsPinned);
}

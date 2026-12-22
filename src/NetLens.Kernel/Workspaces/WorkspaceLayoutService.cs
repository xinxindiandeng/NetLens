namespace NetLens.Kernel.Workspaces;

using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 工作区布局服务（UI 规范 §26.2 / §26.3 / §26.5）：面板显隐、坞宽、激活面板、分组折叠与筛选预设的单一事实源；
/// 变更经 <see cref="IWorkspacePanelStateStore"/> 落盘（去抖 + 原子写，失败不阻塞界面，W8）。
/// </summary>
public sealed class WorkspaceLayoutService
{
    private readonly IWorkspacePanelStateStore _store;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly object _gate = new();
    private readonly HashSet<string> _known = new(StringComparer.Ordinal);
    private WorkspaceLayoutState? _state;

    /// <summary>构造布局服务。</summary>
    /// <param name="store">布局持久化存储。</param>
    /// <param name="log">日志接收器（保存异常记 <c>WKS-2001</c>）。</param>
    /// <param name="clock">时钟。</param>
    public WorkspaceLayoutService(IWorkspacePanelStateStore store, ILogSink? log = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>布局状态变化（显隐 / 宽度 / 激活面板 / 分组折叠 / 预设）。</summary>
    public event EventHandler? Changed;

    /// <summary>当前布局状态（首次访问时同步加载；JSON 存储加载为同步完成，不阻塞 UI 线程）。</summary>
    public WorkspaceLayoutState State
    {
        get
        {
            EnsureLoaded();
            return _state!;
        }
    }

    /// <summary>当前详情坞宽度（px）：读取记忆并夹取，未记录时用默认值。</summary>
    public double DockWidth
    {
        get => State.PanelWidths.TryGetValue(WorkspaceLayoutDefaults.DockWidthKey, out var width)
            ? WorkspaceLayoutDefaults.ClampDockWidth(width)
            : WorkspaceLayoutDefaults.DefaultDockWidth;
        set
        {
            EnsureLoaded();
            var current = _state!;
            var clamped = WorkspaceLayoutDefaults.ClampDockWidthInt(value);
            if (current.PanelWidths.TryGetValue(WorkspaceLayoutDefaults.DockWidthKey, out var existing) && existing == clamped)
            {
                return;
            }

            var widths = new Dictionary<string, int>(current.PanelWidths, StringComparer.Ordinal)
            {
                [WorkspaceLayoutDefaults.DockWidthKey] = clamped,
            };
            Update(current with { PanelWidths = widths });
        }
    }

    /// <summary>当前激活面板 Id（空表示未记录）。</summary>
    public string ActivePanelId
    {
        get => State.ActivePanelId;
        set
        {
            EnsureLoaded();
            var next = value ?? string.Empty;
            if (string.Equals(_state!.ActivePanelId, next, StringComparison.Ordinal))
            {
                return;
            }

            Update(_state with { ActivePanelId = next });
        }
    }

    /// <summary>最近使用的筛选预设 Id（可空）。</summary>
    public string? FilterPresetId
    {
        get => State.FilterPresetId;
        set
        {
            EnsureLoaded();
            if (string.Equals(_state!.FilterPresetId, value, StringComparison.Ordinal))
            {
                return;
            }

            Update(_state with { FilterPresetId = value });
        }
    }

    /// <summary>登记已知面板 Id（用于首次落盘显隐时物化完整可见集合）。</summary>
    /// <param name="panelId">面板 Id。</param>
    public void Track(string panelId)
    {
        if (!string.IsNullOrWhiteSpace(panelId))
        {
            lock (_gate)
            {
                _known.Add(panelId);
            }
        }
    }

    /// <summary>批量登记已知面板 Id。</summary>
    /// <param name="panelIds">面板 Id 集合。</param>
    public void Track(IEnumerable<string> panelIds)
    {
        ArgumentNullException.ThrowIfNull(panelIds);
        foreach (var id in panelIds)
        {
            Track(id);
        }
    }

    /// <summary>确保布局已加载（加载失败由存储回退默认并记 <c>WKS-2001</c>）。</summary>
    public void EnsureLoaded()
    {
        if (_state is not null)
        {
            return;
        }

        lock (_gate)
        {
            if (_state is not null)
            {
                return;
            }

            var pending = _store.LoadAsync(CancellationToken.None);
            _state = pending.IsCompletedSuccessfully ? pending.Result : pending.AsTask().GetAwaiter().GetResult();
        }
    }

    /// <summary>异步加载布局（重复调用无副作用）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask LoadAsync(CancellationToken ct = default)
    {
        if (_state is not null)
        {
            return;
        }

        var state = await _store.LoadAsync(ct).ConfigureAwait(false);
        lock (_gate)
        {
            _state ??= state;
        }
    }

    /// <summary>面板是否可见：未记录显隐（<see cref="WorkspaceLayoutState.VisiblePanelIds"/> 为空）时默认可见。</summary>
    /// <param name="panelId">面板 Id。</param>
    public bool IsPanelVisible(string panelId)
    {
        if (string.IsNullOrEmpty(panelId))
        {
            return false;
        }

        var state = State;
        return state.VisiblePanelIds.Count == 0 || state.VisiblePanelIds.Contains(panelId, StringComparer.Ordinal);
    }

    /// <summary>记住面板显隐；返回值表示状态是否发生变化。</summary>
    /// <param name="panelId">面板 Id。</param>
    /// <param name="visible">是否可见。</param>
    public bool SetPanelVisible(string panelId, bool visible)
    {
        if (string.IsNullOrWhiteSpace(panelId))
        {
            return false;
        }

        EnsureLoaded();
        lock (_gate)
        {
            _known.Add(panelId);
        }

        var current = _state!;
        var visibleIds = new HashSet<string>(StringComparer.Ordinal);
        if (current.VisiblePanelIds.Count == 0)
        {
            // 首次落盘显隐：把已知面板全部物化进可见集合，再应用本次切换
            lock (_gate)
            {
                foreach (var id in _known)
                {
                    visibleIds.Add(id);
                }
            }

            visibleIds.Add(panelId);
        }
        else
        {
            foreach (var id in current.VisiblePanelIds)
            {
                visibleIds.Add(id);
            }
        }

        var changed = visible ? visibleIds.Add(panelId) : visibleIds.Remove(panelId);
        if (!changed)
        {
            return false;
        }

        Update(current with { VisiblePanelIds = [.. visibleIds.OrderBy(static id => id, StringComparer.Ordinal)] });
        return true;
    }

    /// <summary>分组是否折叠（未记录默认展开）。</summary>
    /// <param name="group">分组。</param>
    public bool IsGroupCollapsed(WorkspacePanelGroup group) =>
        State.CollapsedGroups.TryGetValue(group.ToString(), out var collapsed) && collapsed;

    /// <summary>记住分组折叠状态；返回值表示状态是否发生变化。</summary>
    /// <param name="group">分组。</param>
    /// <param name="collapsed">是否折叠。</param>
    public bool SetGroupCollapsed(WorkspacePanelGroup group, bool collapsed)
    {
        EnsureLoaded();
        var current = _state!;
        var key = group.ToString();
        if (current.CollapsedGroups.TryGetValue(key, out var existing) && existing == collapsed)
        {
            return false;
        }

        var groups = new Dictionary<string, bool>(current.CollapsedGroups, StringComparer.Ordinal)
        {
            [key] = collapsed,
        };
        Update(current with { CollapsedGroups = groups });
        return true;
    }

    /// <summary>把待保存布局立即写出（去抖存储用；退出或测试时调用）。</summary>
    /// <param name="ct">取消令牌。</param>
    public ValueTask FlushAsync(CancellationToken ct = default) =>
        _store is JsonWorkspacePanelStateStore json
            ? json.FlushAsync(ct)
            : _store.SaveAsync(State, ct);

    private void Update(WorkspaceLayoutState next)
    {
        _state = next;
        Persist();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Persist()
    {
        try
        {
            var pending = _store.SaveAsync(_state!, CancellationToken.None);
            if (!pending.IsCompletedSuccessfully)
            {
                _ = ObserveAsync(pending);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            LogWarn(ex);
        }
    }

    private async Task ObserveAsync(ValueTask pending)
    {
        try
        {
            await pending.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            LogWarn(ex);
        }
    }

    private void LogWarn(Exception ex) =>
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Warn,
            "NetLens.Kernel.Workspaces",
            LogEvents.WorkspaceLayoutFallback,
            $"布局保存失败（保留内存状态）：{ex.GetType().Name}",
            ex));
}

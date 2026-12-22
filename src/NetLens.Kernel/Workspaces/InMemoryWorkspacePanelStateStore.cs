namespace NetLens.Kernel.Workspaces;

/// <summary>内存布局状态存储（测试与无落盘宿主用）：保存即生效，无文件 I/O。</summary>
public sealed class InMemoryWorkspacePanelStateStore : IWorkspacePanelStateStore
{
    private readonly object _gate = new();
    private WorkspaceLayoutState _state = WorkspaceLayoutState.Default;

    /// <summary>最近一次保存的状态。</summary>
    public WorkspaceLayoutState Current
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>保存调用次数（测试断言去抖 / 次数用）。</summary>
    public int SaveCount { get; private set; }

    /// <inheritdoc />
    public ValueTask<WorkspaceLayoutState> LoadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return ValueTask.FromResult(_state);
        }
    }

    /// <inheritdoc />
    public ValueTask SaveAsync(WorkspaceLayoutState state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(state);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            _state = state;
            SaveCount++;
        }

        return ValueTask.CompletedTask;
    }
}

namespace NetLens.Kernel.Workspaces;

/// <summary>布局状态持久化契约（UI 规范 §26.3 / §26.7）：去抖 500 ms、原子写，坏文件回退默认并记 <c>WKS-2001</c>（W8）。</summary>
public interface IWorkspacePanelStateStore
{
    /// <summary>加载布局；缺失或损坏时回退 <see cref="WorkspaceLayoutState.Default"/>（损坏文件备份并记 <c>WKS-2001</c>）。</summary>
    /// <param name="ct">取消令牌。</param>
    ValueTask<WorkspaceLayoutState> LoadAsync(CancellationToken ct);

    /// <summary>保存布局（实现负责去抖 500 ms 与原子写；失败记 <c>WKS-2001</c> 且不阻塞调用方）。</summary>
    /// <param name="state">布局状态。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask SaveAsync(WorkspaceLayoutState state, CancellationToken ct);
}

namespace NetLens.Kernel.Scheduling;

/// <summary>受管子进程句柄（仅由 <see cref="IProcessSupervisor"/> 创建；主文档 §3.6.1）。</summary>
public interface IProcessHandle
{
    /// <summary>所属槽位键。</summary>
    string SlotKey { get; }

    /// <summary>进程 ID。</summary>
    int Pid { get; }

    /// <summary>是否已退出。</summary>
    bool HasExited { get; }

    /// <summary>标准输入流。</summary>
    Stream StandardInput { get; }

    /// <summary>进程退出任务（结果为退出码）。</summary>
    Task<int> Exited { get; }

    /// <summary>按行读取标准输出。</summary>
    /// <param name="ct">取消令牌。</param>
    IAsyncEnumerable<string> ReadLinesAsync(CancellationToken ct);

    /// <summary>写入一行标准输入。</summary>
    /// <param name="line">一行文本。</param>
    /// <param name="ct">取消令牌。</param>
    Task WriteLineAsync(string line, CancellationToken ct);

    /// <summary>终止进程（可选连同进程树）。</summary>
    /// <param name="ct">取消令牌。</param>
    ValueTask KillTreeAsync(CancellationToken ct);
}

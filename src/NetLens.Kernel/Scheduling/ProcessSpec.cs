namespace NetLens.Kernel.Scheduling;

/// <summary>子进程启动规格（仅 <c>IProcessSupervisor</c> 实现可调用 <see cref="System.Diagnostics.Process.Start()"/>；主文档 §3.6.1）。</summary>
public sealed record ProcessSpec
{
    /// <summary>同类进程槽位键（如 <c>tshark</c>/<c>python</c>/<c>plugin-host</c>）。</summary>
    public string SlotKey { get; init; } = string.Empty;

    /// <summary>可执行文件绝对路径。</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>参数数组（不得拼接 shell 命令）。</summary>
    public IReadOnlyList<string> Arguments { get; init; } = [];

    /// <summary>工作目录（可空）。</summary>
    public string? WorkingDirectory { get; init; }

    /// <summary>环境变量白名单（可空）。</summary>
    public IReadOnlyDictionary<string, string>? Environment { get; init; }

    /// <summary>资源限制。</summary>
    public ProcessLimits Limits { get; init; } = new();

    /// <summary>是否重定向标准输入（默认是）。</summary>
    public bool RedirectStdIn { get; init; } = true;
}

namespace NetLens.Kernel.Scheduling;

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 受管子进程调度最小实现（主文档 §3.6.1 / §16.5）：按槽位限制并发、启动真实子进程、
/// 读取标准输出/写入标准输入、终止进程树并汇总槽位快照。
/// 说明：资源限制（内存/CPU 硬上限）与崩溃自动重启退避/熔断策略尚未实现，
/// 当前只记录异常退出并释放槽位，不伪造重启或限制生效。
/// </summary>
public sealed class ProcessSupervisor : IProcessSupervisor, IDisposable
{
    private const string Category = "NetLens.Kernel.Scheduling.ProcessSupervisor";
    private const int DefaultMaxPerSlot = 4;
    private const int DefaultMaxStderrBytes = 1024 * 1024;

    private readonly object _sync = new();
    private readonly Dictionary<string, SlotState> _slots = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _slotLimits = new(StringComparer.Ordinal);
    private readonly int _defaultMaxPerSlot;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private int _disposed;

    /// <summary>创建进程监督器。</summary>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    /// <param name="defaultMaxPerSlot">每槽位默认并发上限（默认 4）。</param>
    /// <param name="slotLimits">按槽位键覆盖并发上限（可空）。</param>
    public ProcessSupervisor(
        ILogSink? log = null,
        IClock? clock = null,
        int defaultMaxPerSlot = DefaultMaxPerSlot,
        IReadOnlyDictionary<string, int>? slotLimits = null)
    {
        if (defaultMaxPerSlot <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(defaultMaxPerSlot), "槽位并发上限必须大于 0。");
        }

        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _defaultMaxPerSlot = defaultMaxPerSlot;
        if (slotLimits is not null)
        {
            foreach (var pair in slotLimits)
            {
                if (pair.Value > 0)
                {
                    _slotLimits[pair.Key] = pair.Value;
                }
            }
        }
    }

    /// <inheritdoc />
    public ValueTask<IProcessHandle> StartAsync(ProcessSpec spec, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ct.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (string.IsNullOrWhiteSpace(spec.SlotKey) || string.IsNullOrWhiteSpace(spec.FileName))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "prc.invalid_spec", "子进程规格非法：SlotKey 与 FileName 不能为空。"));
        }

        var slot = GetSlot(spec.SlotKey);
        lock (_sync)
        {
            if (slot.CircuitOpen)
            {
                LogWarn(LogEvents.ProcessSlotFull, $"进程槽位熔断：{spec.SlotKey}");
                throw new NetLensException(new ErrorInfo(ErrorKind.Timeout, "prc.circuit_open", $"子进程槽位已熔断：{spec.SlotKey}。", Retryable: true));
            }

            if (slot.Active >= slot.Max)
            {
                LogWarn(LogEvents.ProcessSlotFull, $"进程槽位已满：{spec.SlotKey}（上限 {slot.Max}）");
                throw new NetLensException(new ErrorInfo(ErrorKind.Timeout, "prc.slot_full", $"子进程槽位已满：{spec.SlotKey}（上限 {slot.Max}）。", Retryable: true));
            }

            slot.Active++;
        }

        Process? process = null;
        try
        {
            var startInfo = BuildStartInfo(spec);
            process = new Process { StartInfo = startInfo, EnableRaisingEvents = false };
            if (!process.Start())
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Network, "prc.start_failed", $"子进程启动失败：{spec.FileName}。", Retryable: true));
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NetLensException)
        {
            process?.Dispose();
            lock (_sync)
            {
                slot.Active = Math.Max(0, slot.Active - 1);
            }

            var error = ex is NetLensException lens ? lens.Error : new ErrorInfo(ErrorKind.Network, "prc.start_failed", $"子进程启动失败：{spec.FileName} {ex.Message}", Retryable: true);
            LogWarn(LogEvents.ProcessRestartFailed, $"子进程启动失败：{spec.SlotKey} {ex.Message}");
            throw new NetLensException(error);
        }

        var handle = new ProcessHandle(this, slot, spec.SlotKey, process, spec);
        lock (_sync)
        {
            slot.Handles.Add(handle);
        }

        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.ProcessLifecycle, $"受管子进程启动：{spec.SlotKey} PID={handle.Pid}"));
        return ValueTask.FromResult<IProcessHandle>(handle);
    }

    /// <inheritdoc />
    public IReadOnlyList<ProcessSlotSnapshot> Snapshot()
    {
        lock (_sync)
        {
            return [.. _slots.Values
                .OrderBy(static slot => slot.SlotKey, StringComparer.Ordinal)
                .Select(static slot => new ProcessSlotSnapshot(
                    slot.SlotKey,
                    slot.Active,
                    slot.Max,
                    slot.Restarts,
                    slot.CircuitOpen,
                    Math.Round(slot.CpuMs, 3),
                    slot.PeakWorkingSetMB))];
        }
    }

    /// <inheritdoc />
    public async Task ShutdownAllAsync(TimeSpan grace, CancellationToken ct)
    {
        if (grace < TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(grace), "宽限时间不能为负。");
        }

        List<ProcessHandle> handles;
        lock (_sync)
        {
            handles = [.. _slots.Values.SelectMany(static slot => slot.Handles)];
        }

        if (handles.Count == 0)
        {
            return;
        }

        foreach (var handle in handles)
        {
            handle.CloseStandardInput();
        }

        var exitTasks = handles.Select(static handle => (Task)handle.Exited).ToArray();
        if (exitTasks.Length > 0)
        {
            var allExited = Task.WhenAll(exitTasks);
            var delay = Task.Delay(grace, ct);
            _ = await Task.WhenAny(allExited, delay).ConfigureAwait(false);
        }

        foreach (var handle in handles)
        {
            if (handle.HasExited)
            {
                continue;
            }

            try
            {
                await handle.KillTreeAsync(ct).ConfigureAwait(false);
            }
            catch (NetLensException ex)
            {
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, LogEvents.ProcessCleanupFailed, $"子进程清理失败：{handle.SlotKey} {ex.Error.Message}", ex));
            }
        }
    }

    /// <summary>释放监督器：终止仍存活的受管子进程。</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        List<ProcessHandle> handles;
        lock (_sync)
        {
            handles = [.. _slots.Values.SelectMany(static slot => slot.Handles)];
        }

        foreach (var handle in handles)
        {
            try
            {
                if (!handle.HasExited)
                {
                    handle.KillTreeAsync(CancellationToken.None).AsTask().GetAwaiter().GetResult();
                }
            }
            catch (NetLensException ex)
            {
                _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Error, Category, LogEvents.ProcessCleanupFailed, $"子进程释放清理失败：{handle.SlotKey} {ex.Error.Message}", ex));
            }
        }
    }

    private static ProcessStartInfo BuildStartInfo(ProcessSpec spec)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = spec.FileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = spec.RedirectStdIn,
            CreateNoWindow = true,
        };
        if (!string.IsNullOrWhiteSpace(spec.WorkingDirectory))
        {
            startInfo.WorkingDirectory = spec.WorkingDirectory;
        }

        foreach (var argument in spec.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        if (spec.Environment is not null)
        {
            foreach (var pair in spec.Environment)
            {
                startInfo.Environment[pair.Key] = pair.Value;
            }
        }

        return startInfo;
    }

    private SlotState GetSlot(string slotKey)
    {
        lock (_sync)
        {
            if (_slots.TryGetValue(slotKey, out var existing))
            {
                return existing;
            }

            var max = _slotLimits.TryGetValue(slotKey, out var configured) ? configured : _defaultMaxPerSlot;
            var created = new SlotState(slotKey, max);
            _slots[slotKey] = created;
            return created;
        }
    }

    private void OnProcessExited(ProcessHandle handle, int exitCode, double cpuMs, long peakWorkingSetMB)
    {
        lock (_sync)
        {
            var slot = handle.Slot;
            slot.Active = Math.Max(0, slot.Active - 1);
            slot.Handles.Remove(handle);
            slot.CpuMs += cpuMs;
            slot.PeakWorkingSetMB = Math.Max(slot.PeakWorkingSetMB, peakWorkingSetMB);
        }

        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Info, Category, LogEvents.ProcessLifecycle, $"受管子进程退出：{handle.SlotKey} PID={handle.Pid} 退出码 {exitCode}"));
        if (exitCode != 0)
        {
            LogWarn(LogEvents.ProcessRestartFailed, $"子进程异常退出：{handle.SlotKey} PID={handle.Pid} 退出码 {exitCode}");
        }
    }

    private void LogWarn(string code, string message) =>
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, code, message));

    private sealed class SlotState
    {
        public SlotState(string slotKey, int max)
        {
            SlotKey = slotKey;
            Max = max;
        }

        public string SlotKey { get; }

        public int Max { get; }

        public int Active { get; set; }

        public int Restarts { get; set; }

        public bool CircuitOpen { get; set; }

        public double CpuMs { get; set; }

        public long PeakWorkingSetMB { get; set; }

        public HashSet<ProcessHandle> Handles { get; } = [];
    }

    private sealed class ProcessHandle : IProcessHandle
    {
        private readonly ProcessSupervisor _owner;
        private readonly Process _process;
        private readonly bool _redirectStdIn;
        private readonly Task<int> _exitTask;
        private readonly int _pid;
        private int _disposed;

        public ProcessHandle(ProcessSupervisor owner, SlotState slot, string slotKey, Process process, ProcessSpec spec)
        {
            _owner = owner;
            Slot = slot;
            SlotKey = slotKey;
            _process = process;
            _redirectStdIn = spec.RedirectStdIn;
            _pid = process.Id;
            _exitTask = WaitExitAsync();
        }

        public SlotState Slot { get; }

        public string SlotKey { get; }

        public int Pid => _pid;

        public bool HasExited
        {
            get
            {
                try
                {
                    return _process.HasExited;
                }
                catch (InvalidOperationException)
                {
                    return true;
                }
            }
        }

        public Stream StandardInput => _process.StandardInput.BaseStream;

        public Task<int> Exited => _exitTask;

        public async IAsyncEnumerable<string> ReadLinesAsync([EnumeratorCancellation] CancellationToken ct)
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                string? line;
                try
                {
                    line = await _process.StandardOutput.ReadLineAsync(ct).ConfigureAwait(false);
                }
                catch (ObjectDisposedException)
                {
                    yield break;
                }
                catch (InvalidOperationException)
                {
                    yield break;
                }

                if (line is null)
                {
                    yield break;
                }

                yield return line;
            }
        }

        public async Task WriteLineAsync(string line, CancellationToken ct)
        {
            ArgumentNullException.ThrowIfNull(line);
            ct.ThrowIfCancellationRequested();
            if (!_redirectStdIn || HasExited)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "prc.stdin_unavailable", $"子进程标准输入不可用（已退出或未重定向）：{SlotKey}。"));
            }

            try
            {
                await _process.StandardInput.WriteLineAsync(line.AsMemory(), ct).ConfigureAwait(false);
                await _process.StandardInput.FlushAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Storage, "prc.stdin_failed", $"写入子进程标准输入失败：{SlotKey} {ex.Message}", Retryable: true));
            }
        }

        public async ValueTask KillTreeAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (HasExited)
            {
                return;
            }

            try
            {
                _process.Kill(entireProcessTree: true);
            }
            catch (InvalidOperationException)
            {
                return;
            }
            catch (Win32Exception ex)
            {
                _owner._log.Write(new LogEntry(_owner._clock.UtcNow, LogLevel.Error, Category, LogEvents.ProcessCleanupFailed, $"终止子进程失败：{SlotKey} {ex.Message}", ex));
                throw new NetLensException(new ErrorInfo(ErrorKind.Storage, "prc.kill_failed", $"终止子进程失败：{SlotKey} {ex.Message}", Retryable: true));
            }

            try
            {
                await _exitTask.WaitAsync(TimeSpan.FromSeconds(2), ct).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // 等待退出超时不阻断调用方，退出任务完成时会释放槽位。
            }
        }

        public void CloseStandardInput()
        {
            if (!_redirectStdIn)
            {
                return;
            }

            try
            {
                _process.StandardInput.Close();
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or ObjectDisposedException)
            {
                // 进程已退出或标准输入已关闭：无需处理。
            }
        }

        private async Task<int> WaitExitAsync()
        {
            try
            {
                await _process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (InvalidOperationException)
            {
                // 进程未启动或已释放：按未知退出处理。
                _owner.OnProcessExited(this, -1, 0, 0);
                return -1;
            }

            var exitCode = -1;
            var cpuMs = 0.0;
            var peakMB = 0L;
            try
            {
                exitCode = _process.ExitCode;
                cpuMs = _process.TotalProcessorTime.TotalMilliseconds;
                peakMB = _process.PeakWorkingSet64 / (1024 * 1024);
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // 读取进程指标失败时保留默认值。
            }

            _owner.OnProcessExited(this, exitCode, cpuMs, peakMB);
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _process.Dispose();
            }

            return exitCode;
        }
    }
}

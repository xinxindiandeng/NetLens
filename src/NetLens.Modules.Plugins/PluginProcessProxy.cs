namespace NetLens.Modules.Plugins;

using System.Diagnostics;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 进程外插件代理（M15，<c>ProcessIsolated</c> 形态）：启动 <c>NetLens.PluginHost</c> 子进程，
/// 以行分隔 JSON 协议转发 <c>ping</c> / <c>load</c> / <c>unload</c> / 自定义 <c>CallAsync</c>；
/// 单次调用默认 5 秒超时，超时强杀进程并抛 <see cref="ErrorKind.Timeout"/>；
/// 进程异常退出记 <see cref="LogEvents.PluginHostCrashed"/>（<c>PLG-3001</c>）并抛 <see cref="ErrorKind.Internal"/>。
/// </summary>
public sealed class PluginProcessProxy : IAsyncDisposable
{
    /// <summary>进程外宿主程序集文件名。</summary>
    public const string HostAssemblyName = "NetLens.PluginHost.dll";

    /// <summary>默认单次调用超时（毫秒）。</summary>
    public const int DefaultCallTimeoutMs = 5000;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _pluginId;
    private readonly string _hostCommand;
    private readonly IReadOnlyList<string> _hostArguments;
    private readonly TimeSpan _timeout;
    private readonly ModuleLogContext? _log;
    private readonly IClock _clock;
    private Process? _process;
    private StreamWriter? _stdin;
    private StreamReader? _stdout;
    private long _nextId;
    private bool _disposed;

    /// <summary>构造代理（不启动进程，首次调用时懒启动）。</summary>
    /// <param name="pluginId">插件标识。</param>
    /// <param name="hostCommand">宿主进程可执行文件（如 <c>dotnet</c>）。</param>
    /// <param name="hostArguments">宿主参数（如宿主程序集路径）。</param>
    /// <param name="callTimeout">单次调用超时（缺省 5 秒）。</param>
    /// <param name="log">日志接收器（可选）。</param>
    /// <param name="clock">时钟（可选）。</param>
    public PluginProcessProxy(
        string pluginId,
        string hostCommand,
        IReadOnlyList<string>? hostArguments = null,
        TimeSpan? callTimeout = null,
        ILogSink? log = null,
        IClock? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginId);
        ArgumentException.ThrowIfNullOrWhiteSpace(hostCommand);
        _pluginId = pluginId.Trim();
        _hostCommand = hostCommand;
        _hostArguments = hostArguments ?? [];
        _timeout = callTimeout ?? TimeSpan.FromMilliseconds(DefaultCallTimeoutMs);
        if (_timeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(callTimeout), "调用超时必须大于 0。");
        }

        _log = log is null ? null : new ModuleLogContext(log, "M15", "NetLens.Modules.Plugins.PluginProcessProxy");
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>宿主进程是否在运行。</summary>
    public bool IsRunning => _process is { HasExited: false };

    /// <summary>启动宿主进程（幂等）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task StartAsync(CancellationToken ct = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureStarted();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>ping 宿主，返回 <c>pong</c>。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<string> PingAsync(CancellationToken ct = default)
    {
        var result = await SendAsync("ping", null, ct).ConfigureAwait(false);
        return result.ValueKind == JsonValueKind.String ? result.GetString() ?? string.Empty : result.ToString();
    }

    /// <summary>通知宿主加载插件目录。</summary>
    /// <param name="pluginDirectory">插件目录。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string> LoadAsync(string pluginDirectory, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pluginDirectory);
        var result = await SendAsync("load", new Dictionary<string, object?>
        {
            ["pluginId"] = _pluginId,
            ["directory"] = pluginDirectory,
        }, ct).ConfigureAwait(false);
        return result.ValueKind == JsonValueKind.String ? result.GetString() ?? string.Empty : result.ToString();
    }

    /// <summary>通知宿主卸载当前插件。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<string> UnloadAsync(CancellationToken ct = default)
    {
        var result = await SendAsync("unload", new Dictionary<string, object?> { ["pluginId"] = _pluginId }, ct).ConfigureAwait(false);
        return result.ValueKind == JsonValueKind.String ? result.GetString() ?? string.Empty : result.ToString();
    }

    /// <summary>转发一次方法调用；失败 / 超时 / 宿主退出抛 <see cref="NetLensException"/>。</summary>
    /// <param name="method">方法名。</param>
    /// <param name="arguments">参数（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask<JsonElement> CallAsync(string method, IReadOnlyDictionary<string, object?>? arguments = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(method);
        return await SendAsync(method.Trim(), arguments, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (IsRunning)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await SendAsync("shutdown", null, cts.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // 关闭握手失败直接强杀，不阻塞释放。
            }
        }

        KillProcess();
        _gate.Dispose();
        GC.SuppressFinalize(this);
    }

    private async Task<JsonElement> SendAsync(string method, IReadOnlyDictionary<string, object?>? arguments, CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            EnsureStarted();
            var id = Interlocked.Increment(ref _nextId);
            var payload = new Dictionary<string, object?> { ["id"] = id, ["method"] = method };
            if (arguments is not null)
            {
                foreach (var (key, value) in arguments)
                {
                    payload[key] = value;
                }
            }

            var request = JsonSerializer.Serialize(payload);
            await _stdin!.WriteLineAsync(request.AsMemory(), ct).ConfigureAwait(false);
            await _stdin.FlushAsync(ct).ConfigureAwait(false);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(_timeout);
            string? line;
            try
            {
                line = await _stdout!.ReadLineAsync(timeoutCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                KillProcess();
                throw new NetLensException(new ErrorInfo(ErrorKind.Timeout, "plugin.host.timeout", $"进程外插件宿主 {_timeout.TotalMilliseconds:0} ms 内未响应：{method}。"));
            }

            if (line is null)
            {
                var exit = _process is { HasExited: true } process ? process.ExitCode : -1;
                KillProcess();
                LogCrash($"进程退出（退出码 {exit}）");
                throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "plugin.host.exited", $"进程外插件宿主已退出（退出码 {exit}），插件 {_pluginId} 调用 {method} 失败。"));
            }

            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.TryGetProperty("id", out var responseId) && responseId.ValueKind == JsonValueKind.Number && responseId.TryGetInt64(out var parsed) && parsed != id)
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "plugin.host.protocol", $"进程外插件宿主响应序号不匹配：期望 {id}，实际 {parsed}。"));
            }

            if (root.TryGetProperty("ok", out var ok) && ok.ValueKind == JsonValueKind.True)
            {
                return root.TryGetProperty("result", out var result) ? result.Clone() : default;
            }

            var message = root.TryGetProperty("error", out var errorElement) && errorElement.ValueKind == JsonValueKind.String
                ? errorElement.GetString() ?? "未知错误"
                : "未知错误";
            throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "plugin.host.error", $"进程外插件宿主返回错误：{message}"));
        }
        catch (JsonException ex)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "plugin.host.protocol", $"进程外插件宿主响应不是合法 JSON：{ex.Message}"), ex);
        }
        finally
        {
            _gate.Release();
        }
    }

    private void EnsureStarted()
    {
        if (IsRunning)
        {
            return;
        }

        KillProcess();
        var startInfo = new ProcessStartInfo
        {
            FileName = _hostCommand,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in _hostArguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            var process = Process.Start(startInfo) ?? throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "plugin.host.start_failed", $"无法启动进程外插件宿主：{_hostCommand}"));
            _process = process;
            _stdin = process.StandardInput;
            _stdin.AutoFlush = false;
            _stdout = process.StandardOutput;
        }
        catch (Exception ex) when (ex is not NetLensException)
        {
            KillProcess();
            LogCrash($"启动失败：{ex.Message}");
            throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "plugin.host.start_failed", $"无法启动进程外插件宿主：{ex.Message}"), ex);
        }
    }

    private void KillProcess()
    {
        try
        {
            _stdin?.Dispose();
        }
        catch (Exception)
        {
            // 忽略管道释放异常。
        }

        try
        {
            _stdout?.Dispose();
        }
        catch (Exception)
        {
            // 忽略管道释放异常。
        }

        if (_process is { } process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    process.WaitForExit(1000);
                }
            }
            catch (Exception)
            {
                // 进程可能已退出，忽略。
            }

            process.Dispose();
        }

        _process = null;
        _stdin = null;
        _stdout = null;
    }

    private void LogCrash(string reason) =>
        _log?.Error(LogEvents.PluginHostCrashed, $"进程外插件宿主崩溃：{_pluginId} {reason}");
}

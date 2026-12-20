namespace NetLens.Modules.TShark;

using System.ComponentModel;
using System.Diagnostics;
using System.Text;

/// <summary>一次 tshark 子进程运行结果（结构化返回，不向调用方抛异常）。</summary>
/// <param name="Started">进程是否成功启动。</param>
/// <param name="ExitCode">退出码（未启动/超时为 -1）。</param>
/// <param name="StandardOutput">标准输出文本（UTF-8）。</param>
/// <param name="StandardError">标准错误文本（UTF-8）。</param>
/// <param name="TimedOut">是否因超时被中止。</param>
/// <param name="Error">启动/等待失败原因（成功时为 <c>null</c>）。</param>
public sealed record TSharkRunResult(
    bool Started,
    int ExitCode,
    string StandardOutput,
    string StandardError,
    bool TimedOut,
    string? Error = null)
{
    /// <summary>是否成功执行并正常退出（退出码 0 且未超时）。</summary>
    public bool Succeeded => Started && !TimedOut && ExitCode == 0;
}

/// <summary>tshark 进程运行抽象：真实实现为 <see cref="TSharkProcessHost"/>，测试可注入假实现验证兜底逻辑。</summary>
public interface ITSharkProcessRunner
{
    /// <summary>同步运行一次 tshark（参数以数组传递，绝不拼接 shell 命令行）。</summary>
    TSharkRunResult Run(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout);
}

/// <summary>
/// tshark 子进程宿主：按参数数组启动（<c>UseShellExecute=false</c>、无窗口）、并发读取 stdout/stderr、
/// 超时强杀整个进程树；启动失败/超时/非零退出都以 <see cref="TSharkRunResult"/> 结构化返回。
/// </summary>
public sealed class TSharkProcessHost : ITSharkProcessRunner
{
    /// <summary>构造宿主。</summary>
    /// <param name="defaultTimeout">默认单次调用超时（缺省 5 秒）。</param>
    public TSharkProcessHost(TimeSpan? defaultTimeout = null) =>
        DefaultTimeout = defaultTimeout is { } t && t > TimeSpan.Zero ? t : TimeSpan.FromSeconds(5);

    /// <summary>默认单次调用超时。</summary>
    public TimeSpan DefaultTimeout { get; }

    /// <inheritdoc />
    public TSharkRunResult Run(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);
        ArgumentNullException.ThrowIfNull(arguments);
        var effectiveTimeout = timeout > TimeSpan.Zero ? timeout : DefaultTimeout;
        return RunAsync(executablePath, arguments, effectiveTimeout).GetAwaiter().GetResult();
    }

    private static async Task<TSharkRunResult> RunAsync(string executablePath, IReadOnlyList<string> arguments, TimeSpan timeout)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executablePath,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var argument in arguments)
        {
            // 参数逐个进入 ArgumentList（.NET 负责转义），拒绝 shell 拼接注入。
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                return new TSharkRunResult(false, -1, string.Empty, string.Empty, false, "进程未能启动。");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return new TSharkRunResult(false, -1, string.Empty, string.Empty, false, ex.Message);
        }

        // 异步读取两路输出，避免子进程写满管道导致互相等待死锁。
        var outputTask = process.StandardOutput.ReadToEndAsync();
        var errorTask = process.StandardError.ReadToEndAsync();
        var timedOut = false;
        using var timeoutCts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = true;
            TryKillTree(process);
        }

        var (stdout, stderr) = await CollectOutputAsync(outputTask, errorTask).ConfigureAwait(false);
        var exitCode = timedOut ? -1 : TryGetExitCode(process);
        return new TSharkRunResult(true, exitCode, stdout, stderr, timedOut, timedOut ? $"超过 {timeout.TotalSeconds:0.#} 秒未退出。" : null);
    }

    private static async Task<(string Output, string Error)> CollectOutputAsync(Task<string> outputTask, Task<string> errorTask)
    {
        // 强杀后给读取任务短暂收尾时间；仍未完成时放弃等待（结果仍可用，避免宿主卡死）。
        var completed = Task.WhenAll(outputTask, errorTask);
        if (await Task.WhenAny(completed, Task.Delay(TimeSpan.FromSeconds(1))).ConfigureAwait(false) != completed)
        {
            return (outputTask.IsCompletedSuccessfully ? outputTask.Result : string.Empty, errorTask.IsCompletedSuccessfully ? errorTask.Result : string.Empty);
        }

        try
        {
            await completed.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            return (string.Empty, string.Empty);
        }

        return (outputTask.Result, errorTask.Result);
    }

    private static void TryKillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or Win32Exception)
        {
            // 进程可能已自行退出，或平台不支持进程树强杀：忽略，交由读取任务收尾。
        }
    }

    private static int TryGetExitCode(Process process)
    {
        try
        {
            return process.HasExited ? process.ExitCode : -1;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return -1;
        }
    }
}

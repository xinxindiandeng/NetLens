namespace NetLens.Modules.DeviceBridge;

using System.ComponentModel;
using System.Diagnostics;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;

/// <summary>
/// ADB 命令客户端（M11）：以参数数组调用 adb 可执行文件（不拼 shell），带超时与进程清理。
/// 可注入命令执行委托以便测试；未找到 adb 时返回失败结果而非抛异常。
/// </summary>
public sealed class AdbClient
{
    private readonly string _adbPath;
    private readonly TimeSpan _timeout;
    private readonly Func<IReadOnlyList<string>, TimeSpan, CancellationToken, Task<AdbCommandResult>> _runner;

    /// <summary>构造 ADB 客户端。</summary>
    /// <param name="adbPath">adb 可执行文件路径或名称（缺省 <c>adb</c>）。</param>
    /// <param name="timeout">单条命令超时（缺省 10 秒）。</param>
    /// <param name="runner">自定义命令执行委托（测试注入；缺省启动真实进程）。</param>
    public AdbClient(
        string? adbPath = null,
        TimeSpan? timeout = null,
        Func<IReadOnlyList<string>, TimeSpan, CancellationToken, Task<AdbCommandResult>>? runner = null)
    {
        _adbPath = string.IsNullOrWhiteSpace(adbPath) ? "adb" : adbPath.Trim();
        _timeout = timeout is { TotalMilliseconds: > 0 } ? timeout.Value : TimeSpan.FromSeconds(10);
        _runner = runner ?? ((args, limit, ct) => RunProcessAsync(_adbPath, args, limit, ct));
    }

    /// <summary>adb 可执行文件路径或名称。</summary>
    public string AdbPath => _adbPath;

    /// <summary>单条命令超时。</summary>
    public TimeSpan Timeout => _timeout;

    /// <summary>列出已连接设备（解析 <c>adb devices -l</c>）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<AdbDevice>> DevicesAsync(CancellationToken ct = default)
    {
        var result = await ExecAsync(["devices", "-l"], ct).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return [];
        }

        var devices = new List<AdbDevice>();
        foreach (var raw in result.StandardOutput.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("List of devices", StringComparison.OrdinalIgnoreCase) || line.StartsWith('*'))
            {
                continue;
            }

            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                continue;
            }

            string? model = null;
            foreach (var part in parts)
            {
                if (part.StartsWith("model:", StringComparison.Ordinal))
                {
                    model = part["model:".Length..];
                }
            }

            devices.Add(new AdbDevice(parts[0], parts[1], model));
        }

        return devices;
    }

    /// <summary>在指定设备上执行 shell 命令（作为单个参数传给 adb，不拼本机 shell）。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="command">设备端命令。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string> ShellAsync(string serial, string command, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentException.ThrowIfNullOrWhiteSpace(command);
        var result = await ExecAsync(["-s", serial, "shell", command], ct).ConfigureAwait(false);
        return result.StandardOutput.Trim();
    }

    /// <summary>在指定设备上执行 adb 子命令。</summary>
    /// <param name="serial">设备序列号（空时直接附加参数）。</param>
    /// <param name="arguments">adb 参数（不含 adb 本身）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AdbCommandResult> ExecAsync(string serial, IReadOnlyList<string> arguments, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(serial);
        ArgumentNullException.ThrowIfNull(arguments);
        var args = new List<string> { "-s", serial };
        args.AddRange(arguments);
        return ExecAsync(args, ct);
    }

    /// <summary>执行任意 adb 参数数组。</summary>
    /// <param name="arguments">adb 参数（不含 adb 本身）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AdbCommandResult> ExecAsync(IReadOnlyList<string> arguments, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ct.ThrowIfCancellationRequested();
        return _runner(arguments, _timeout, ct);
    }

    /// <summary>建立反向端口转发 <c>adb reverse tcp:devicePort tcp:hostPort</c>。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="devicePort">设备端端口。</param>
    /// <param name="hostPort">本机端口。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AdbCommandResult> ReverseAsync(string serial, int devicePort, int hostPort, CancellationToken ct = default) =>
        ExecAsync(serial, ["reverse", $"tcp:{devicePort}", $"tcp:{hostPort}"], ct);

    /// <summary>移除反向端口转发 <c>adb reverse --remove tcp:devicePort</c>。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="devicePort">设备端端口。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AdbCommandResult> RemoveReverseAsync(string serial, int devicePort, CancellationToken ct = default) =>
        ExecAsync(serial, ["reverse", "--remove", $"tcp:{devicePort}"], ct);

    /// <summary>推送本机文件到设备。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="localPath">本机文件路径。</param>
    /// <param name="remotePath">设备目标路径。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AdbCommandResult> PushAsync(string serial, string localPath, string remotePath, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(remotePath);
        return ExecAsync(serial, ["push", localPath, remotePath], ct);
    }

    private static async Task<AdbCommandResult> RunProcessAsync(string adbPath, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(adbPath)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }

        try
        {
            if (!process.Start())
            {
                return new AdbCommandResult(-1, string.Empty, "无法启动 adb 进程。");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return new AdbCommandResult(-1, string.Empty, $"无法启动 adb：{ex.Message}");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(timeout);
        var stdout = process.StandardOutput.ReadToEndAsync(timeoutCts.Token);
        var stderr = process.StandardError.ReadToEndAsync(timeoutCts.Token);
        try
        {
            await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            TryKill(process);
            return new AdbCommandResult(-1, string.Empty, $"ADB 命令超时（{timeout.TotalSeconds:0}s）。");
        }
        catch (OperationCanceledException)
        {
            TryKill(process);
            throw;
        }

        return new AdbCommandResult(process.ExitCode, await stdout.ConfigureAwait(false), await stderr.ConfigureAwait(false));
    }

    private static void TryKill(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // 进程已退出或无权终止：忽略，交由调用方按超时处理。
        }
    }
}

/// <summary>
/// ADB 设备代理管理器（M11）：通过 <see cref="AdbClient"/> 为指定设备启用 / 恢复 HTTP 代理（ReverseTcp 或 GlobalSetting）
/// 并推送 CA 证书；ADB 不可用或命令失败时返回结构化结果（不伪造成功），失败日志记 <c>BRG-2001</c>。
/// </summary>
public sealed class AdbDeviceManager
{
    private readonly object _sync = new();
    private readonly Dictionary<string, AdbProxySetup> _active = new(StringComparer.Ordinal);
    private readonly AdbClient _client;
    private readonly ModuleLogContext? _log;

    /// <summary>构造 ADB 设备管理器。</summary>
    /// <param name="client">ADB 客户端。</param>
    /// <param name="log">日志接收器（可空；用于记录 <c>BRG-2001</c>）。</param>
    public AdbDeviceManager(AdbClient client, ILogSink? log = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _log = log is null ? null : new ModuleLogContext(log, "M11", "NetLens.Modules.DeviceBridge.AdbDeviceManager");
    }

    /// <summary>ADB 客户端（供上层查询设备列表）。</summary>
    public AdbClient Client => _client;

    /// <summary>当前已启用的代理设置（按序列号）。</summary>
    public IReadOnlyList<AdbProxySetup> ActiveSetups
    {
        get
        {
            lock (_sync)
            {
                return [.. _active.Values.OrderBy(item => item.Serial, StringComparer.Ordinal)];
            }
        }
    }

    /// <summary>列出 ADB 设备。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<AdbDevice>> ListDevicesAsync(CancellationToken ct = default) => _client.DevicesAsync(ct);

    /// <summary>
    /// 为设备启用代理：<see cref="AdbProxyMode.ReverseTcp"/> 建立反向端口转发；
    /// <see cref="AdbProxyMode.GlobalSetting"/> 写入全局 <c>http_proxy</c>（先读取原值以便恢复）。
    /// </summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="options">代理选项。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AdbProxySetupResult> EnableProxyAsync(string serial, AdbProxyOptions options, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        var id = serial?.Trim() ?? string.Empty;
        if (id.Length == 0)
        {
            throw new ArgumentException("ADB 设备序列号不能为空。", nameof(serial));
        }

        if (string.IsNullOrWhiteSpace(options.Host))
        {
            throw new ArgumentException("代理主机不能为空。", nameof(options));
        }

        if (options.Port is < 1 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "代理端口必须在 1–65535 之间。");
        }

        if (options.Mode == AdbProxyMode.ReverseTcp)
        {
            var reverse = await _client.ReverseAsync(id, options.Port, options.Port, ct).ConfigureAwait(false);
            if (!reverse.Succeeded)
            {
                return Failed(id, options, "adb reverse 失败", reverse);
            }

            var setup = new AdbProxySetup(true, id, options.Mode, options.Host, options.Port);
            Store(setup);
            return new AdbProxySetupResult(true, setup);
        }

        var previous = await QueryProxyAsync(id, ct).ConfigureAwait(false);
        _ = await _client.ShellAsync(id, $"settings put global http_proxy {options.Host}:{options.Port}", ct).ConfigureAwait(false);
        var check = await _client.ExecAsync(id, ["shell", "settings", "get", "global", "http_proxy"], ct).ConfigureAwait(false);
        if (!check.Succeeded || !check.StandardOutput.Trim().Equals($"{options.Host}:{options.Port}", StringComparison.OrdinalIgnoreCase))
        {
            return Failed(id, options, "写入全局代理失败", check);
        }

        var global = new AdbProxySetup(true, id, options.Mode, options.Host, options.Port, previous);
        Store(global);
        return new AdbProxySetupResult(true, global);
    }

    /// <summary>恢复设备代理（ReverseTcp 移除反向转发；GlobalSetting 写回原值或清空）。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>存在记录且恢复命令成功时为 <c>true</c>。</returns>
    public async Task<bool> RestoreProxyAsync(string serial, CancellationToken ct = default)
    {
        var id = serial?.Trim() ?? string.Empty;
        if (id.Length == 0)
        {
            return false;
        }

        AdbProxySetup? setup;
        lock (_sync)
        {
            if (!_active.TryGetValue(id, out setup))
            {
                return false;
            }
        }

        AdbCommandResult result;
        if (setup.Mode == AdbProxyMode.ReverseTcp)
        {
            result = await _client.RemoveReverseAsync(id, setup.Port, ct).ConfigureAwait(false);
        }
        else
        {
            var restoreValue = string.IsNullOrWhiteSpace(setup.Previous) || setup.Previous.Equals("null", StringComparison.OrdinalIgnoreCase)
                ? ":0"
                : setup.Previous;
            result = await _client.ExecAsync(id, ["shell", "settings", "put", "global", "http_proxy", restoreValue], ct).ConfigureAwait(false);
        }

        if (!result.Succeeded)
        {
            LogFailure(id, "恢复代理失败", result);
            return false;
        }

        lock (_sync)
        {
            _active.Remove(id);
        }

        return true;
    }

    /// <summary>查询设备当前全局代理值（<c>null</c> 或 <c>:0</c> 视为未设置，返回 <c>null</c>）。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string?> QueryProxyAsync(string serial, CancellationToken ct = default)
    {
        var result = await _client.ExecAsync(serial, ["shell", "settings", "get", "global", "http_proxy"], ct).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return null;
        }

        var value = result.StandardOutput.Trim();
        return value.Length == 0 || value.Equals("null", StringComparison.OrdinalIgnoreCase) || value == ":0" ? null : value;
    }

    /// <summary>推送 CA 证书到设备下载目录（<c>/sdcard/Download/netlens-ca.pem</c>）。</summary>
    /// <param name="serial">设备序列号。</param>
    /// <param name="certificatePath">本机证书文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>推送命令成功时为 <c>true</c>。</returns>
    public async Task<bool> PushCertificateAsync(string serial, string certificatePath, CancellationToken ct = default)
    {
        var result = await _client.PushAsync(serial, certificatePath, "/sdcard/Download/netlens-ca.pem", ct).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            LogFailure(serial, "推送证书失败", result);
            return false;
        }

        return true;
    }

    private void Store(AdbProxySetup setup)
    {
        lock (_sync)
        {
            _active[setup.Serial] = setup;
        }
    }

    private AdbProxySetupResult Failed(string serial, AdbProxyOptions options, string action, AdbCommandResult result)
    {
        LogFailure(serial, action, result);
        var reason = string.IsNullOrWhiteSpace(result.StandardError) ? action : $"{action}：{result.StandardError.Trim()}";
        return new AdbProxySetupResult(false, new AdbProxySetup(false, serial, options.Mode, options.Host, options.Port), reason);
    }

    private void LogFailure(string serial, string action, AdbCommandResult result)
    {
        var detail = string.IsNullOrWhiteSpace(result.StandardError) ? $"exit={result.ExitCode}" : $"exit={result.ExitCode} stderr={result.StandardError.Trim()}";
        _log?.Warn(LogEvents.AdbCommandFailed, $"ADB 命令失败：{serial} {action}（{detail}）");
    }
}

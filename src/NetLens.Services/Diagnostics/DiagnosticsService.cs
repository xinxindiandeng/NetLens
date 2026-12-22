namespace NetLens.Services.Diagnostics;

using System.Text;
using System.Text.Json;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>日志查询条件（时间升序返回最近匹配项）。</summary>
/// <param name="MinLevel">最低等级（空为 Trace）。</param>
/// <param name="CategoryPrefix">分类前缀（忽略大小写）。</param>
/// <param name="SessionId">会话 ID 精确匹配。</param>
/// <param name="FlowId">流 ID 精确匹配。</param>
/// <param name="PacketId">包 ID 精确匹配。</param>
/// <param name="Text">消息/事件码/分类关键字（忽略大小写）。</param>
/// <param name="Max">最多返回条数（1–4096，默认 500）。</param>
/// <param name="Source">来源筛选：事件码前缀或分类子串（忽略大小写；界面日志面板同语义）。</param>
public sealed record LogQuery(
    LogLevel? MinLevel = null,
    string? CategoryPrefix = null,
    long? SessionId = null,
    long? FlowId = null,
    long? PacketId = null,
    string? Text = null,
    int Max = 500,
    string? Source = null);

/// <summary>故障事件（诊断服务记录的异常/失败事实，只存元数据）。</summary>
/// <param name="Id">故障 ID。</param>
/// <param name="At">发生时间。</param>
/// <param name="Category">来源分类。</param>
/// <param name="EventId">事件码。</param>
/// <param name="Message">说明。</param>
/// <param name="ExceptionType">异常类型名（无异常为 <c>null</c>）。</param>
/// <param name="SessionId">关联会话（可选）。</param>
public sealed record FaultEvent(
    Guid Id,
    DateTimeOffset At,
    string Category,
    string EventId,
    string Message,
    string? ExceptionType = null,
    long? SessionId = null);

/// <summary>模块健康快照。</summary>
/// <param name="Id">模块 ID。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="AssemblyName">程序集名。</param>
/// <param name="Loaded">是否已加载。</param>
/// <param name="Required">是否必选。</param>
/// <param name="SizeBudgetKB">体积预算（KB）。</param>
/// <param name="DependsOn">依赖模块 ID。</param>
public sealed record ModuleHealth(
    string Id,
    string DisplayName,
    string AssemblyName,
    bool Loaded,
    bool Required,
    int SizeBudgetKB,
    IReadOnlyList<string> DependsOn);

/// <summary>诊断包导出选项。</summary>
/// <param name="IncludeLogs">是否包含最近日志。</param>
/// <param name="IncludeFaults">是否包含故障记录。</param>
/// <param name="IncludeEnvironment">是否包含运行环境。</param>
/// <param name="IncludeSessionSample">是否包含会话样本（当前仅记录会话总数，不导出包内容）。</param>
/// <param name="RedactPayload">是否脱敏消息与异常文本（仅保留事件码/分类/等级等元数据）。</param>
public sealed record DiagnosticsExportOptions(
    bool IncludeLogs = true,
    bool IncludeFaults = true,
    bool IncludeEnvironment = true,
    bool IncludeSessionSample = false,
    bool RedactPayload = true);

/// <summary>诊断包导出结果。</summary>
/// <param name="Path">输出文件绝对路径。</param>
/// <param name="Bytes">文件字节数。</param>
/// <param name="ExportedAt">导出时间。</param>
/// <param name="LogCount">包含的日志条数。</param>
/// <param name="FaultCount">包含的故障条数。</param>
/// <param name="ModuleCount">包含的模块健康条数。</param>
public sealed record DiagnosticsBundle(
    string Path,
    long Bytes,
    DateTimeOffset ExportedAt,
    int LogCount,
    int FaultCount,
    int ModuleCount);

/// <summary>
/// 诊断服务（主文档 §5 <c>DiagnosticsService</c>）：日志查询/订阅、故障记录与查询、模块健康、
/// 诊断包与崩溃报告导出；只读聚合既有日志环与模块注册表，不改写会话数据。
/// </summary>
public sealed class DiagnosticsService
{
    private const string ExportFormat = "netlens.diagnostics/1";
    private const int MaxFaults = 256;
    private const int MaxExportLogs = 4096;
    private static readonly JsonSerializerOptions BundleJson = new() { WriteIndented = true };

    private readonly RingBufferLogSink _logs;
    private readonly IModuleRegistry? _modules;
    private readonly IClock _clock;
    private readonly object _faultGate = new();
    private readonly Queue<FaultEvent> _faults = new();

    /// <summary>构造诊断服务。</summary>
    /// <param name="logs">内存环形日志落点。</param>
    /// <param name="modules">模块注册表（可选；未提供时模块健康为空）。</param>
    /// <param name="clock">时钟。</param>
    public DiagnosticsService(RingBufferLogSink logs, IModuleRegistry? modules = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(logs);
        _logs = logs;
        _modules = modules;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>按条件查询最近日志（时间升序；最多 <see cref="LogQuery.Max"/> 条）。</summary>
    /// <param name="query">查询条件。</param>
    public IReadOnlyList<LogEntry> QueryLogs(LogQuery query)
    {
        ArgumentNullException.ThrowIfNull(query);
        var minLevel = query.MinLevel ?? LogLevel.Trace;
        var category = string.IsNullOrWhiteSpace(query.CategoryPrefix) ? null : query.CategoryPrefix.Trim();
        var source = string.IsNullOrWhiteSpace(query.Source) ? null : query.Source.Trim();
        var text = string.IsNullOrWhiteSpace(query.Text) ? null : query.Text.Trim();
        var max = Math.Clamp(query.Max, 1, MaxExportLogs);
        return _logs.Snapshot(
            entry => entry.Level >= minLevel
                && (category is null || entry.Category.StartsWith(category, StringComparison.OrdinalIgnoreCase))
                && (source is null
                    || entry.EventId.StartsWith(source, StringComparison.OrdinalIgnoreCase)
                    || entry.Category.Contains(source, StringComparison.OrdinalIgnoreCase))
                && (query.SessionId is null || entry.SessionId == query.SessionId)
                && (query.FlowId is null || entry.FlowId == query.FlowId)
                && (query.PacketId is null || entry.PacketId == query.PacketId)
                && (text is null
                    || entry.Message.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || entry.EventId.Contains(text, StringComparison.OrdinalIgnoreCase)
                    || entry.Category.Contains(text, StringComparison.OrdinalIgnoreCase)),
            max);
    }

    /// <summary>记录一条故障（内存保留最近 256 条，不写会话库）。</summary>
    /// <param name="fault">故障事件。</param>
    /// <param name="ct">取消令牌。</param>
    public Task RecordFaultAsync(FaultEvent fault, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fault);
        ct.ThrowIfCancellationRequested();
        lock (_faultGate)
        {
            _faults.Enqueue(fault);
            while (_faults.Count > MaxFaults)
            {
                _faults.Dequeue();
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>查询故障记录（最新在前，最多 <paramref name="max"/> 条）。</summary>
    /// <param name="max">最多返回条数（1–256，默认 100）。</param>
    public IReadOnlyList<FaultEvent> QueryFaults(int max = 100)
    {
        var limit = Math.Clamp(max, 1, MaxFaults);
        lock (_faultGate)
        {
            return [.. _faults.Reverse().Take(limit)];
        }
    }

    /// <summary>取模块健康列表（注册表未提供时返回空）。</summary>
    public IReadOnlyList<ModuleHealth> GetModuleHealth()
    {
        if (_modules is null)
        {
            return [];
        }

        return
        [
            .. _modules.Descriptors.Select(descriptor => new ModuleHealth(
                descriptor.Id,
                descriptor.DisplayName,
                descriptor.AssemblyName,
                _modules.IsLoaded(descriptor.Id),
                descriptor.Required,
                descriptor.SizeBudgetKB,
                descriptor.DependsOn)),
        ];
    }

    /// <summary>订阅新写入的日志（仅转发等级不低于 <paramref name="minLevel"/> 的条目；释放返回值即取消订阅）。</summary>
    /// <param name="minLevel">最低等级。</param>
    /// <param name="onEntry">回调（在写入线程调用）。</param>
    public IDisposable SubscribeLogs(LogLevel minLevel, Action<LogEntry> onEntry)
    {
        ArgumentNullException.ThrowIfNull(onEntry);
        void Handler(LogEntry entry)
        {
            if (entry.Level < minLevel)
            {
                return;
            }

            try
            {
                onEntry(entry);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // 订阅者异常不得影响日志写入与抓包主链路。
            }
        }

        _logs.EntryWritten += Handler;
        return new Subscription(() => _logs.EntryWritten -= Handler);
    }

    /// <summary>导出诊断包（JSON 文件，先写同目录临时文件再原子替换）；失败返回结构化错误。</summary>
    /// <param name="options">导出选项。</param>
    /// <param name="outputPath">输出文件路径。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<Result<DiagnosticsBundle>> ExportDiagnosticsAsync(DiagnosticsExportOptions options, string outputPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            return Result<DiagnosticsBundle>.Failure(new ErrorInfo(ErrorKind.Validation, "diagnostics.empty_path", "诊断包输出路径不能为空。"));
        }

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(outputPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return Result<DiagnosticsBundle>.Failure(new ErrorInfo(ErrorKind.Validation, "diagnostics.invalid_path", $"诊断包输出路径非法：{ex.Message}"));
        }

        var exportedAt = _clock.UtcNow;
        var logs = options.IncludeLogs ? _logs.Snapshot(null, MaxExportLogs) : Array.Empty<LogEntry>();
        var faults = options.IncludeFaults ? QueryFaults(MaxFaults) : Array.Empty<FaultEvent>();
        var modules = options.IncludeEnvironment ? GetModuleHealth() : Array.Empty<ModuleHealth>();
        var payload = BuildPayload(options, exportedAt, logs, faults, modules);
        var tempPath = fullPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 32 * 1024, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, payload, BundleJson, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(tempPath, fullPath, overwrite: true);
            var bytes = new FileInfo(fullPath).Length;
            return Result<DiagnosticsBundle>.Success(new DiagnosticsBundle(fullPath, bytes, exportedAt, logs.Count, faults.Count, modules.Count));
        }
        catch (OperationCanceledException)
        {
            TryDelete(tempPath);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            TryDelete(tempPath);
            return Result<DiagnosticsBundle>.Failure(new ErrorInfo(
                ErrorKind.Storage,
                "diagnostics.export_failed",
                $"诊断包导出失败：{ex.Message}"));
        }
    }

    /// <summary>生成崩溃报告文本（Markdown），含故障元数据与最近 20 条日志摘要。</summary>
    /// <param name="fatal">故障事件。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<string> ExportCrashReportAsync(FaultEvent fatal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(fatal);
        ct.ThrowIfCancellationRequested();
        var builder = new StringBuilder();
        builder.AppendLine("# NetLens 崩溃报告");
        builder.AppendLine();
        builder.Append("- 故障 ID：").AppendLine(fatal.Id.ToString("D"));
        builder.Append("- 时间：").AppendLine(fatal.At.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        builder.Append("- 事件码：").AppendLine(fatal.EventId);
        builder.Append("- 分类：").AppendLine(fatal.Category);
        builder.Append("- 说明：").AppendLine(fatal.Message);
        if (!string.IsNullOrEmpty(fatal.ExceptionType))
        {
            builder.Append("- 异常类型：").AppendLine(fatal.ExceptionType);
        }

        builder.Append("- 宿主：").AppendLine(RuntimeCapabilities.Current.ToString());
        builder.AppendLine();
        builder.AppendLine("## 最近日志");
        foreach (var entry in _logs.Snapshot(null, 20))
        {
            builder.Append("- ").Append(entry.At.ToString("O", System.Globalization.CultureInfo.InvariantCulture))
                .Append(" [").Append(entry.Level).Append("] ").Append(entry.EventId).Append(' ').Append(entry.Category)
                .Append('：').AppendLine(entry.Message);
        }

        return Task.FromResult(builder.ToString());
    }

    private static Dictionary<string, object?> BuildPayload(
        DiagnosticsExportOptions options,
        DateTimeOffset exportedAt,
        IReadOnlyList<LogEntry> logs,
        IReadOnlyList<FaultEvent> faults,
        IReadOnlyList<ModuleHealth> modules)
    {
        var payload = new Dictionary<string, object?>
        {
            ["format"] = ExportFormat,
            ["exportedAt"] = exportedAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        };
        if (options.IncludeEnvironment)
        {
            payload["environment"] = new Dictionary<string, object?>
            {
                ["hostProfile"] = RuntimeCapabilities.Current.ToString(),
                ["dynamicCodeSupported"] = RuntimeCapabilities.DynamicCodeSupported,
                ["dynamicPlugins"] = RuntimeCapabilities.DynamicPlugins,
                ["runtimeScripting"] = RuntimeCapabilities.RuntimeScripting,
                ["compiledFilters"] = RuntimeCapabilities.CompiledFilters,
                ["os"] = Environment.OSVersion.VersionString,
                ["framework"] = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
                ["redactPayload"] = options.RedactPayload,
            };
            payload["modules"] = modules.Select(static module => new Dictionary<string, object?>
            {
                ["id"] = module.Id,
                ["displayName"] = module.DisplayName,
                ["assemblyName"] = module.AssemblyName,
                ["loaded"] = module.Loaded,
                ["required"] = module.Required,
                ["sizeBudgetKB"] = module.SizeBudgetKB,
                ["dependsOn"] = module.DependsOn,
            }).ToList();
        }

        if (options.IncludeLogs)
        {
            payload["logs"] = logs.Select(entry => new Dictionary<string, object?>
            {
                ["at"] = entry.At.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                ["level"] = entry.Level.ToString(),
                ["category"] = entry.Category,
                ["eventId"] = entry.EventId,
                ["message"] = options.RedactPayload ? null : entry.Message,
                ["exceptionType"] = options.RedactPayload ? null : entry.Exception?.GetType().Name,
                ["sessionId"] = entry.SessionId,
                ["flowId"] = entry.FlowId,
                ["packetId"] = entry.PacketId,
            }).ToList();
        }

        if (options.IncludeFaults)
        {
            payload["faults"] = faults.Select(fault => new Dictionary<string, object?>
            {
                ["id"] = fault.Id.ToString("D"),
                ["at"] = fault.At.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
                ["category"] = fault.Category,
                ["eventId"] = fault.EventId,
                ["message"] = options.RedactPayload ? null : fault.Message,
                ["exceptionType"] = options.RedactPayload ? null : fault.ExceptionType,
                ["sessionId"] = fault.SessionId,
            }).ToList();
        }

        if (options.IncludeSessionSample)
        {
            // 不导出包内容与会话数据；仅标记已请求样本（避免误以为包含载荷）。
            payload["sessionSample"] = new Dictionary<string, object?> { ["included"] = false, ["reason"] = "诊断包不导出会话载荷" };
        }

        return payload;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 清理临时文件失败不掩盖主错误。
        }
    }

    private sealed class Subscription(Action unsubscribe) : IDisposable
    {
        private Action? _unsubscribe = unsubscribe;

        public void Dispose() => Interlocked.Exchange(ref _unsubscribe, null)?.Invoke();
    }
}

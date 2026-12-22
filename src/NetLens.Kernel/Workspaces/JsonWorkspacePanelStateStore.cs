namespace NetLens.Kernel.Workspaces;

using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>
/// 布局状态 JSON 落盘（<c>config/workspace.json</c>，UI 规范 §26.7）：去抖 500 ms、临时文件 + 原子替换；
/// 坏文件 / Schema 不兼容回退默认布局、备份为 <c>.bad</c> 并记 <c>WKS-2001</c> Warn（W8，不阻塞启动）。
/// </summary>
public sealed class JsonWorkspacePanelStateStore : IWorkspacePanelStateStore, IDisposable
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _path;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly TimeSpan _debounce;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly object _gate = new();
    private WorkspaceLayoutState? _pending;
    private CancellationTokenSource? _pendingCts;
    private bool _disposed;

    /// <summary>构造 JSON 状态存储。</summary>
    /// <param name="path">布局文件路径。</param>
    /// <param name="log">日志接收器（<c>WKS-2001</c>）。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="debounce">保存去抖时长（缺省 500 ms；测试可传 <see cref="TimeSpan.Zero"/> 立即写）。</param>
    public JsonWorkspacePanelStateStore(string path, ILogSink? log = null, IClock? clock = null, TimeSpan? debounce = null)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw new ArgumentException("布局文件路径不能为空。", nameof(path));
        }

        _path = System.IO.Path.GetFullPath(path);
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _debounce = debounce ?? TimeSpan.FromMilliseconds(500);
    }

    /// <summary>落盘路径。</summary>
    public string Path => _path;

    /// <inheritdoc />
    public ValueTask<WorkspaceLayoutState> LoadAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!File.Exists(_path))
            {
                return ValueTask.FromResult(WorkspaceLayoutState.Default);
            }

            var json = File.ReadAllText(_path, Encoding.UTF8);
            var file = JsonSerializer.Deserialize<LayoutFile>(json, Options);
            if (file is null || file.SchemaVersion != WorkspaceLayoutState.CurrentSchemaVersion)
            {
                return ValueTask.FromResult(Recover($"Schema 版本不匹配（文件 {file?.SchemaVersion.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "空"}，当前 {WorkspaceLayoutState.CurrentSchemaVersion}）"));
            }

            return ValueTask.FromResult(FromFile(file));
        }
        catch (JsonException ex)
        {
            return ValueTask.FromResult(Recover($"JSON 解析失败：{ex.Message}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            LogWarn($"布局读取失败，回退默认布局：{ex.GetType().Name}", ex);
            return ValueTask.FromResult(WorkspaceLayoutState.Default);
        }
    }

    /// <inheritdoc />
    public ValueTask SaveAsync(WorkspaceLayoutState state, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_debounce <= TimeSpan.Zero)
        {
            return WriteAtomicAsync(state, ct);
        }

        CancellationTokenSource cts;
        lock (_gate)
        {
            _pending = state;
            _pendingCts?.Cancel();
            _pendingCts?.Dispose();
            cts = new CancellationTokenSource();
            _pendingCts = cts;
        }

        _ = DebouncedWriteAsync(state, cts.Token);
        return ValueTask.CompletedTask;
    }

    /// <summary>立即写出待保存布局（去抖窗口内的最后一次状态）；无待保存内容时不动作。</summary>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask FlushAsync(CancellationToken ct = default)
    {
        WorkspaceLayoutState? pending;
        lock (_gate)
        {
            pending = _pending;
            _pending = null;
            _pendingCts?.Cancel();
            _pendingCts?.Dispose();
            _pendingCts = null;
        }

        if (pending is not null)
        {
            await WriteAtomicAsync(pending, ct).ConfigureAwait(false);
        }

        // 等待进行中的写入完成（去抖为 0 时 SaveAsync 直接异步写）。
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        _writeGate.Release();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        WorkspaceLayoutState? pending;
        lock (_gate)
        {
            pending = _pending;
            _pending = null;
            _pendingCts?.Cancel();
            _pendingCts?.Dispose();
            _pendingCts = null;
        }

        if (pending is not null)
        {
            // 退出时尽力落盘：失败只记日志，不阻断关闭。
            WriteAtomicAsync(pending, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        }

        GC.SuppressFinalize(this);
    }

    private async Task DebouncedWriteAsync(WorkspaceLayoutState state, CancellationToken ct)
    {
        try
        {
            await Task.Delay(_debounce, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_gate)
        {
            if (_disposed || !ReferenceEquals(_pending, state))
            {
                return;
            }

            _pending = null;
        }

        await WriteAtomicAsync(state, CancellationToken.None).ConfigureAwait(false);
    }

    private async ValueTask WriteAtomicAsync(WorkspaceLayoutState state, CancellationToken ct)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        var temp = _path + ".tmp";
        try
        {
            var directory = System.IO.Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(ToFile(state), Options);
            await File.WriteAllTextAsync(temp, json, Utf8NoBom, ct).ConfigureAwait(false);
            File.Move(temp, _path, overwrite: true);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            TryDelete(temp);
            LogWarn($"布局保存失败（保留内存状态）：{ex.GetType().Name}", ex);
        }
        finally
        {
            _writeGate.Release();
        }
    }

    private WorkspaceLayoutState Recover(string reason)
    {
        var backup = _path + ".bad";
        try
        {
            if (File.Exists(_path))
            {
                File.Move(_path, backup, overwrite: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogWarn($"坏布局文件备份失败：{ex.GetType().Name}", ex);
        }

        LogWarn($"布局文件损坏或版本不兼容，已回退默认布局并备份为 {System.IO.Path.GetFileName(backup)}：{reason}", null);
        return WorkspaceLayoutState.Default;
    }

    private static WorkspaceLayoutState FromFile(LayoutFile file)
    {
        var visible = (file.VisiblePanelIds ?? [])
            .Where(static id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var widths = new Dictionary<string, int>(StringComparer.Ordinal);
        if (file.PanelWidths is not null)
        {
            foreach (var (key, value) in file.PanelWidths)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    widths[key] = value;
                }
            }
        }

        var collapsed = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (file.CollapsedGroups is not null)
        {
            foreach (var (key, value) in file.CollapsedGroups)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    collapsed[key] = value;
                }
            }
        }

        return new WorkspaceLayoutState(
            visible,
            file.ActivePanelId ?? string.Empty,
            widths,
            collapsed,
            file.FilterPresetId,
            file.SchemaVersion);
    }

    private static LayoutFile ToFile(WorkspaceLayoutState state) => new()
    {
        SchemaVersion = state.SchemaVersion,
        VisiblePanelIds = [.. state.VisiblePanelIds],
        ActivePanelId = state.ActivePanelId,
        PanelWidths = new Dictionary<string, int>(state.PanelWidths, StringComparer.Ordinal),
        CollapsedGroups = new Dictionary<string, bool>(state.CollapsedGroups, StringComparer.Ordinal),
        FilterPresetId = state.FilterPresetId,
    };

    private void LogWarn(string message, Exception? exception) =>
        _log.Write(new LogEntry(
            _clock.UtcNow,
            LogLevel.Warn,
            "NetLens.Kernel.Workspaces",
            LogEvents.WorkspaceLayoutFallback,
            message,
            exception));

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
            // 临时文件清理失败不影响主流程（下次原子写会覆盖）。
        }
    }

    private sealed class LayoutFile
    {
        public int SchemaVersion { get; set; }

        public List<string>? VisiblePanelIds { get; set; }

        public string? ActivePanelId { get; set; }

        public Dictionary<string, int>? PanelWidths { get; set; }

        public Dictionary<string, bool>? CollapsedGroups { get; set; }

        public string? FilterPresetId { get; set; }
    }
}

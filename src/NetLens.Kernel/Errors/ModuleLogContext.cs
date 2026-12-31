namespace NetLens.Kernel.Errors;

using System.Globalization;
using NetLens.Kernel.Contracts;

/// <summary>
/// 模块 / 类内日志门面（§11.2）：封装 Category + ModuleId + 采样 + 环境上下文（Scope 附加会话 / 流 / 包等字段）；
/// 消息模板占位符用 <see cref="string.Format(IFormatProvider, string, object?)"/> 填充（固定 InvariantCulture）。
/// </summary>
public sealed class ModuleLogContext
{
    private readonly ILogSink _sink;
    private readonly LogSampler? _sampler;
    private readonly AsyncLocal<ScopeState?> _scope = new();

    /// <summary>构造模块日志门面。</summary>
    /// <param name="sink">日志落点。</param>
    /// <param name="moduleId">模块 ID（如 <c>M01</c>）。</param>
    /// <param name="category">分类（如 <c>NetLens.Modules.Capture.PcapCaptureSource</c>）。</param>
    /// <param name="sampler">可选采样器（为 <c>null</c> 时不额外采样）。</param>
    public ModuleLogContext(ILogSink sink, string moduleId, string category, LogSampler? sampler = null)
    {
        ArgumentNullException.ThrowIfNull(sink);
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleId);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        _sink = sink;
        ModuleId = moduleId;
        Category = category;
        _sampler = sampler;
    }

    /// <summary>模块 ID。</summary>
    public string ModuleId { get; }

    /// <summary>分类。</summary>
    public string Category { get; }

    /// <summary>底层日志落点（需要向下层组件传递时使用）。</summary>
    public ILogSink Sink => _sink;

    /// <summary>指定级别在当前落点下是否启用。</summary>
    /// <param name="level">日志级别。</param>
    public bool IsEnabled(LogLevel level) => level >= _sink.MinLevel;

    /// <summary>Trace 级日志。</summary>
    public void Trace(string eventId, string message, params object?[] args) => Log(LogLevel.Trace, eventId, message, null, args);

    /// <summary>Debug 级日志。</summary>
    public void Debug(string eventId, string message, params object?[] args) => Log(LogLevel.Debug, eventId, message, null, args);

    /// <summary>Info 级日志。</summary>
    public void Info(string eventId, string message, params object?[] args) => Log(LogLevel.Info, eventId, message, null, args);

    /// <summary>Warn 级日志。</summary>
    public void Warn(string eventId, string message, params object?[] args) => Log(LogLevel.Warn, eventId, message, null, args);

    /// <summary>Error 级日志（带异常）。</summary>
    public void Error(string eventId, string message, Exception ex, params object?[] args) => Log(LogLevel.Error, eventId, message, ex, args);

    /// <summary>Error 级日志。</summary>
    public void Error(string eventId, string message, params object?[] args) => Log(LogLevel.Error, eventId, message, null, args);

    /// <summary>按指定级别写入（供日志级别由外部传入的调用点复用，避免各处重复 switch）。</summary>
    /// <param name="level">日志级别。</param>
    /// <param name="eventId">事件码。</param>
    /// <param name="message">消息模板（无参时原样输出）。</param>
    /// <param name="args">模板参数。</param>
    public void Log(LogLevel level, string eventId, string message, params object?[] args) => Log(level, eventId, message, null, args);

    /// <summary>按指定级别写入带异常的日志（级别由外部传入）。</summary>
    /// <param name="level">日志级别。</param>
    /// <param name="eventId">事件码。</param>
    /// <param name="message">消息。</param>
    /// <param name="ex">异常。</param>
    public void Log(LogLevel level, string eventId, string message, Exception? ex) => Log(level, eventId, message, ex, null);

    /// <summary>
    /// 建立环境上下文（当前异步流内生效）：后续日志自动附加会话 / 流 / 包 / 交换 / 设备字段；释放返回值恢复上一层。
    /// </summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="flowId">流 ID。</param>
    /// <param name="packetId">包 ID。</param>
    /// <param name="exchangeId">交换 ID。</param>
    /// <param name="deviceId">设备 ID。</param>
    /// <param name="userAction">用户动作。</param>
    /// <param name="traceId">链路跟踪 Id（为 <c>null</c> 时沿用外层）。</param>
    public IDisposable Scope(
        long? sessionId = null,
        long? flowId = null,
        long? packetId = null,
        long? exchangeId = null,
        string? deviceId = null,
        string? userAction = null,
        Guid? traceId = null)
    {
        var previous = _scope.Value;
        var next = new ScopeState(sessionId, flowId, packetId, exchangeId, deviceId, userAction, traceId ?? previous?.TraceId);
        _scope.Value = next;
        return new ScopeToken(this, previous);
    }

    private void Log(LogLevel level, string eventId, string message, Exception? exception, object?[]? args)
    {
        if (level < _sink.MinLevel)
        {
            return;
        }

        var text = args is { Length: > 0 }
            ? string.Format(CultureInfo.InvariantCulture, message, args)
            : message;
        var state = _scope.Value;
        var entry = new LogEntry(
            DateTimeOffset.UtcNow,
            level,
            Category,
            eventId,
            text,
            exception,
            state?.TraceId ?? Guid.Empty,
            state?.SessionId,
            state?.FlowId,
            state?.PacketId,
            state?.ExchangeId,
            ModuleId,
            state?.DeviceId,
            state?.UserAction);
        if (_sampler is not null && !_sampler.ShouldWrite(in entry))
        {
            return;
        }

        _sink.Write(in entry);
    }

    private sealed record ScopeState(
        long? SessionId,
        long? FlowId,
        long? PacketId,
        long? ExchangeId,
        string? DeviceId,
        string? UserAction,
        Guid? TraceId);

    private sealed class ScopeToken : IDisposable
    {
        private readonly ModuleLogContext _owner;
        private ScopeState? _previous;
        private bool _disposed;

        public ScopeToken(ModuleLogContext owner, ScopeState? previous)
        {
            _owner = owner;
            _previous = previous;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _owner._scope.Value = _previous;
            _previous = null;
        }
    }
}

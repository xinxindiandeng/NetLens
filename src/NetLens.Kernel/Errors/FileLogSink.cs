namespace NetLens.Kernel.Errors;

using System.Globalization;
using System.Text;
using System.Threading.Channels;
using NetLens.Kernel.Contracts;

/// <summary>
/// 文件日志落点（§11.2，F90）：有界队列异步写盘 + 按体积轮转（活动文件 <c>{prefix}.log</c>，超过上限滚动为
/// <c>{prefix}-yyyyMMdd-HHmmss-fff.log</c> 并按 <c>MaxFiles</c> 清理最旧备份）；队列满丢弃并计数。
/// </summary>
public sealed class FileLogSink : ILogSink, IDisposable
{
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(2);
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly string _directory;
    private readonly string _prefix;
    private readonly long _maxFileBytes;
    private readonly int _maxFiles;
    private readonly LogLevel _minLevel;
    private readonly Channel<LogEntry> _channel;
    private readonly Task _pump;
    private readonly object _ioGate = new();
    private long _pending;
    private long _dropped;
    private long _writeFailures;
    private int _disposed;
    private StreamWriter? _writer;
    private long _currentBytes;

    /// <summary>构造文件日志落点（构造时不创建目录，首次写入时创建）。</summary>
    /// <param name="directory">日志目录。</param>
    /// <param name="prefix">文件名前缀（缺省 <c>netlens</c>）。</param>
    /// <param name="maxFileBytes">单个活动文件字节上限（超过后轮转）。</param>
    /// <param name="maxFiles">保留文件总数上限（含活动文件；超出的最旧备份被删除）。</param>
    /// <param name="minLevel">最低记录级别（缺省 Info）。</param>
    /// <param name="channelCapacity">异步队列容量（满时丢弃并计数）。</param>
    public FileLogSink(
        string directory,
        string prefix = "netlens",
        long maxFileBytes = 10 * 1024 * 1024,
        int maxFiles = 3,
        LogLevel minLevel = LogLevel.Info,
        int channelCapacity = 8192)
    {
        if (string.IsNullOrWhiteSpace(directory))
        {
            throw new ArgumentException("日志目录不能为空。", nameof(directory));
        }

        if (string.IsNullOrWhiteSpace(prefix))
        {
            throw new ArgumentException("日志文件名前缀不能为空。", nameof(prefix));
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(maxFileBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFiles, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(channelCapacity, 1);
        _directory = directory;
        _prefix = prefix;
        _maxFileBytes = maxFileBytes;
        _maxFiles = maxFiles;
        _minLevel = minLevel;
        _channel = Channel.CreateBounded<LogEntry>(new BoundedChannelOptions(channelCapacity)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait,
        });
        _pump = Task.Run(PumpAsync);
    }

    /// <inheritdoc />
    public LogLevel MinLevel => _minLevel;

    /// <summary>当前活动日志文件的完整路径。</summary>
    public string ActiveFilePath => Path.Combine(_directory, $"{_prefix}.log");

    /// <summary>队列满 / 已释放导致的丢弃条数。</summary>
    public long DroppedCount => Interlocked.Read(ref _dropped);

    /// <summary>写盘异常次数（目录不可写、磁盘错误等；单次失败不抛出）。</summary>
    public long WriteFailures => Interlocked.Read(ref _writeFailures);

    /// <inheritdoc />
    public void Write(in LogEntry entry)
    {
        if (Volatile.Read(ref _disposed) != 0 || entry.Level < _minLevel)
        {
            return;
        }

        Interlocked.Increment(ref _pending);
        if (_channel.Writer.TryWrite(entry))
        {
            return;
        }

        Interlocked.Decrement(ref _pending);
        Interlocked.Increment(ref _dropped);
    }

    /// <inheritdoc />
    public void Flush()
    {
        var deadline = Environment.TickCount64 + (long)FlushTimeout.TotalMilliseconds;
        while (Interlocked.Read(ref _pending) > 0 && Environment.TickCount64 < deadline)
        {
            Thread.Sleep(1);
        }

        lock (_ioGate)
        {
            try
            {
                _writer?.Flush();
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _writeFailures);
            }
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _channel.Writer.TryComplete();
        try
        {
            _pump.Wait(FlushTimeout);
        }
        catch (AggregateException)
        {
            // 后台写循环异常已在写盘路径计数；释放阶段不抛出。
        }

        lock (_ioGate)
        {
            CloseWriter();
        }
    }

    private async Task PumpAsync()
    {
        try
        {
            // 逐条写出后，在队列排空时立即 Flush：StreamWriter 默认缓冲 1KB、FileStream 再攒 4KB，
            // 若只在退出时刷盘，低流量阶段（会话刚停止、无新日志）日志尾部会长时间缺行或留下半行；
            // 队列一空就刷盘，既保证日志可实时诊断，又避免每条日志都触发一次系统调用。
            while (await _channel.Reader.WaitToReadAsync().ConfigureAwait(false))
            {
                while (_channel.Reader.TryRead(out var entry))
                {
                    try
                    {
                        WriteEntry(entry);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref _pending);
                    }
                }

                FlushDrained();
            }
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _writeFailures);
        }
    }

    private void FlushDrained()
    {
        lock (_ioGate)
        {
            try
            {
                _writer?.Flush();
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _writeFailures);
            }
        }
    }

    private void WriteEntry(in LogEntry entry)
    {
        lock (_ioGate)
        {
            try
            {
                EnsureWriter();
                if (_writer is null)
                {
                    return;
                }

                var line = Format(entry);
                var bytes = Utf8NoBom.GetByteCount(line) + 1;
                if (_currentBytes > 0 && _currentBytes + bytes > _maxFileBytes)
                {
                    Rotate();
                }

                if (_writer is null)
                {
                    return;
                }

                _writer.Write(line);
                _writer.Write('\n');
                _currentBytes += bytes;
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _writeFailures);
                CloseWriter();
            }
        }
    }

    private void EnsureWriter()
    {
        if (_writer is not null)
        {
            return;
        }

        Directory.CreateDirectory(_directory);
        var stream = new FileStream(ActiveFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
        _currentBytes = stream.Length;
        _writer = new StreamWriter(stream, Utf8NoBom);
    }

    private void Rotate()
    {
        CloseWriter();
        var active = ActiveFilePath;
        if (File.Exists(active))
        {
            if (_maxFiles <= 1)
            {
                File.Delete(active);
            }
            else
            {
                var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
                var backup = Path.Combine(_directory, $"{_prefix}-{stamp}.log");
                var suffix = 1;
                while (File.Exists(backup))
                {
                    backup = Path.Combine(_directory, $"{_prefix}-{stamp}-{suffix++}.log");
                }

                File.Move(active, backup);
                CleanupBackups();
            }
        }

        EnsureWriter();
    }

    private void CleanupBackups()
    {
        var keep = _maxFiles - 1;
        var backups = Directory.EnumerateFiles(_directory, $"{_prefix}-*.log").OrderBy(path => path, StringComparer.Ordinal).ToList();
        var remove = backups.Count - keep;
        for (var i = 0; i < remove; i++)
        {
            File.Delete(backups[i]);
        }
    }

    private void CloseWriter()
    {
        try
        {
            _writer?.Flush();
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _writeFailures);
        }

        try
        {
            _writer?.Dispose();
        }
        catch (Exception)
        {
            Interlocked.Increment(ref _writeFailures);
        }

        _writer = null;
        _currentBytes = 0;
    }

    private static string Format(in LogEntry entry)
    {
        var builder = new StringBuilder(128);
        builder.Append(entry.At.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        builder.Append(" [").Append(entry.Level).Append("] ");
        if (!string.IsNullOrEmpty(entry.EventId))
        {
            builder.Append(entry.EventId).Append(' ');
        }

        builder.Append(entry.Category).Append(": ").Append(entry.Message);
        if (entry.Exception is not null)
        {
            builder.Append(" | ").Append(entry.Exception.GetType().FullName).Append(": ").Append(entry.Exception.Message);
        }

        return builder.ToString();
    }
}

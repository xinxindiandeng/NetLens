namespace NetLens.Modules.Plugins;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 扩展包数据格式中心（M15，§14.3）：登记内置格式与插件 <see cref="IPacketFormat"/>（插件格式须以
/// <c>plugin:&lt;id&gt;</c> 为归属、格式标识以 <c>plugin.&lt;id&gt;.</c> 开头），按魔数探测已登记格式；
/// 写权限与总量上限由 <see cref="PluginFormatHub"/> 负责，本类只做登记与查找（线程安全）。
/// </summary>
public sealed class PacketFormatRegistry
{
    /// <summary>最多登记格式数。</summary>
    public const int MaxFormats = 32;

    private readonly object _sync = new();
    private readonly Dictionary<string, FormatEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>全部已登记格式摘要（按格式标识升序）。</summary>
    public IReadOnlyList<PacketFormatDescriptor> All
    {
        get
        {
            lock (_sync)
            {
                return [.. _entries.Values
                    .Select(entry => new PacketFormatDescriptor(entry.Format.FormatId, entry.Format.DisplayName, entry.Format.FileExtension, entry.Format.Capabilities, entry.Owner))
                    .OrderBy(item => item.FormatId, StringComparer.OrdinalIgnoreCase)];
            }
        }
    }

    /// <summary>已登记格式数量。</summary>
    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    /// <summary>登记格式（同归属同标识覆盖；跨归属冲突、归属非法或超过上限返回 <c>false</c>）。</summary>
    /// <param name="format">格式实现。</param>
    /// <param name="owner">归属（<c>builtin</c> 或 <c>plugin:&lt;id&gt;</c>）。</param>
    public bool Register(IPacketFormat format, string owner = "builtin")
    {
        ArgumentNullException.ThrowIfNull(format);
        var ownerText = (owner ?? string.Empty).Trim();
        var formatId = (format.FormatId ?? string.Empty).Trim();
        if (formatId.Length == 0 || !IsValidOwner(ownerText))
        {
            return false;
        }

        if (ownerText.StartsWith("plugin:", StringComparison.OrdinalIgnoreCase))
        {
            var pluginId = ownerText["plugin:".Length..];
            if (!formatId.StartsWith($"plugin.{pluginId}.", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        lock (_sync)
        {
            if (_entries.TryGetValue(formatId, out var existing))
            {
                if (!string.Equals(existing.Owner, ownerText, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                _entries[formatId] = new FormatEntry(format, ownerText);
                return true;
            }

            if (_entries.Count >= MaxFormats)
            {
                return false;
            }

            _entries[formatId] = new FormatEntry(format, ownerText);
            return true;
        }
    }

    /// <summary>注销格式（归属须匹配，内置格式不可由插件注销）。</summary>
    /// <param name="formatId">格式标识。</param>
    /// <param name="owner">归属。</param>
    public bool Unregister(string formatId, string owner)
    {
        var id = (formatId ?? string.Empty).Trim();
        var ownerText = (owner ?? string.Empty).Trim();
        lock (_sync)
        {
            if (!_entries.TryGetValue(id, out var existing)
                || !string.Equals(existing.Owner, ownerText, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            _entries.Remove(id);
            return true;
        }
    }

    /// <summary>按标识查找格式实现。</summary>
    /// <param name="formatId">格式标识。</param>
    /// <param name="format">格式实现（未找到为 <c>null</c>）。</param>
    public bool TryGet(string formatId, out IPacketFormat? format)
    {
        lock (_sync)
        {
            if (_entries.TryGetValue((formatId ?? string.Empty).Trim(), out var entry))
            {
                format = entry.Format;
                return true;
            }
        }

        format = null;
        return false;
    }

    /// <summary>按魔数探测首个匹配格式（按格式标识升序，可读格式）；无匹配返回 <c>null</c>。</summary>
    /// <param name="head">文件头字节。</param>
    public string? DetectByMagic(ReadOnlySpan<byte> head)
    {
        List<FormatEntry> ordered;
        lock (_sync)
        {
            ordered = [.. _entries.Values
                .Where(entry => entry.Format.Capabilities.CanRead)
                .OrderBy(entry => entry.Format.FormatId, StringComparer.OrdinalIgnoreCase)];
        }

        foreach (var entry in ordered)
        {
            try
            {
                if (entry.Format.CanRead(head))
                {
                    return entry.Format.FormatId;
                }
            }
            catch (Exception)
            {
                // 插件格式探测异常视为不匹配，不阻断其它格式探测。
            }
        }

        return null;
    }

    private static bool IsValidOwner(string owner) =>
        string.Equals(owner, "builtin", StringComparison.OrdinalIgnoreCase)
        || (owner.StartsWith("plugin:", StringComparison.OrdinalIgnoreCase) && owner.Length > "plugin:".Length);

    private sealed record FormatEntry(IPacketFormat Format, string Owner);
}

/// <summary>插件格式写出时的包数据来源委托（由服务层提供只读包快照流）。</summary>
/// <param name="options">写出参数。</param>
/// <param name="ct">取消令牌。</param>
public delegate IAsyncEnumerable<PacketExportItem> PacketExportItemSource(PacketFormatWriteOptions options, CancellationToken ct);

/// <summary>
/// 插件视角的格式读写门面（M15，实现 <see cref="IPacketFormatHub"/>）：
/// 写出前校验 <c>WritePacketFormats</c> 权限（插件归属格式）、总量上限（默认 2 GB）与取消；
/// 读取按 <see cref="PacketFormatReadLimits.MaxPackets"/> 截断；错误统一映射为 <c>Result</c>。
/// </summary>
public sealed class PluginFormatHub : IPacketFormatHub
{
    /// <summary>默认写出总量上限（2 GB）。</summary>
    public const long DefaultMaxTotalBytes = 2L * 1024 * 1024 * 1024;

    private readonly PacketFormatRegistry _registry;
    private readonly PluginManager? _plugins;
    private readonly PacketExportItemSource? _source;
    private readonly long _maxTotalBytes;

    /// <summary>构造格式门面。</summary>
    /// <param name="registry">格式中心。</param>
    /// <param name="plugins">插件管理器（权限校验；为空时插件格式写出一律拒绝）。</param>
    /// <param name="source">包数据来源（为空时写出返回 Unsupported）。</param>
    /// <param name="maxTotalBytes">写出总量上限（字节，默认 2 GB）。</param>
    public PluginFormatHub(
        PacketFormatRegistry registry,
        PluginManager? plugins = null,
        PacketExportItemSource? source = null,
        long maxTotalBytes = DefaultMaxTotalBytes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (maxTotalBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxTotalBytes), "写出总量上限必须大于 0 字节。");
        }

        _registry = registry;
        _plugins = plugins;
        _source = source;
        _maxTotalBytes = maxTotalBytes;
    }

    /// <inheritdoc />
    public IReadOnlyList<PacketFormatDescriptor> List() => _registry.All;

    /// <inheritdoc />
    public async ValueTask<Result<int>> SaveAsync(
        string formatId,
        PacketFormatWriteOptions options,
        Stream output,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(output);
        ct.ThrowIfCancellationRequested();
        if (!_registry.TryGet(formatId, out var format) || format is null)
        {
            return Result<int>.Failure(new ErrorInfo(ErrorKind.NotFound, "plugin.format.unknown", $"未登记的包数据格式：{formatId}。"));
        }

        if (!format.Capabilities.CanWrite)
        {
            return Result<int>.Failure(new ErrorInfo(ErrorKind.Unsupported, "plugin.format.not_writable", $"格式 {format.FormatId} 不支持写出。"));
        }

        var owner = FindOwner(format.FormatId);
        if (owner is not null && owner.StartsWith("plugin:", StringComparison.Ordinal))
        {
            var pluginId = owner["plugin:".Length..];
            if (_plugins is null || !_plugins.GrantedPermissions(pluginId).WritePacketFormats)
            {
                return Result<int>.Failure(new ErrorInfo(ErrorKind.Permission, "plugin.format.permission_denied", $"插件 {pluginId} 未授予 writePacketFormats 权限，不能写出包数据格式。"));
            }
        }

        if (_source is null)
        {
            return Result<int>.Failure(new ErrorInfo(ErrorKind.Unsupported, "plugin.format.no_source", "未提供包数据来源，无法写出。"));
        }

        var counted = 0;
        var limiter = new LimitStream(output, _maxTotalBytes);
        try
        {
            var items = CountAsync(_source(options, ct), () => counted++, ct);
            await format.WriteAsync(items, limiter, options, ct).ConfigureAwait(false);
            return Result<int>.Success(counted);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (FormatLimitExceededException)
        {
            return Result<int>.Failure(new ErrorInfo(ErrorKind.Validation, "plugin.format.total_limit", $"写出数据超过总量上限 {_maxTotalBytes} 字节。"));
        }
        catch (Exception ex)
        {
            return Result<int>.Failure(new ErrorInfo(ErrorKind.Storage, "plugin.format.write_failed", $"格式写出失败：{ex.Message}"));
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PacketImportRecord> OpenAsync(
        string formatId,
        Stream input,
        PacketFormatReadLimits options,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        if (!_registry.TryGet(formatId, out var format) || format is null || !format.Capabilities.CanRead)
        {
            yield break;
        }

        var emitted = 0;
        await foreach (var record in format.ReadAsync(input, options, ct).ConfigureAwait(false))
        {
            ct.ThrowIfCancellationRequested();
            if (options.MaxPackets > 0 && emitted >= options.MaxPackets)
            {
                yield break;
            }

            emitted++;
            yield return record;
        }
    }

    private string? FindOwner(string formatId)
    {
        foreach (var descriptor in _registry.All)
        {
            if (string.Equals(descriptor.FormatId, formatId, StringComparison.OrdinalIgnoreCase))
            {
                return descriptor.Owner;
            }
        }

        return null;
    }

    private static async IAsyncEnumerable<PacketExportItem> CountAsync(
        IAsyncEnumerable<PacketExportItem> items,
        Action onItem,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        await foreach (var item in items.WithCancellation(ct).ConfigureAwait(false))
        {
            onItem();
            yield return item;
        }
    }

    private sealed class FormatLimitExceededException : Exception;

    private sealed class LimitStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _limit;
        private long _written;

        public LimitStream(Stream inner, long limit)
        {
            _inner = inner;
            _limit = limit;
        }

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => _written;

        public override long Position
        {
            get => _written;
            set => throw new NotSupportedException();
        }

        public override void Flush() => _inner.Flush();

        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            Account(count);
            _inner.Write(buffer, offset, count);
        }

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Account(buffer.Length);
            _inner.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
        {
            Account(count);
            return _inner.WriteAsync(buffer, offset, count, cancellationToken);
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Account(buffer.Length);
            return _inner.WriteAsync(buffer, cancellationToken);
        }

        private void Account(int count)
        {
            _written += count;
            if (_written > _limit)
            {
                throw new FormatLimitExceededException();
            }
        }
    }
}

namespace NetLens.Kernel.Models;

/// <summary>包数据格式能力声明（§14.3）。</summary>
public sealed record PacketFormatCapabilities(bool CanRead, bool CanWrite, bool SupportsStreaming = false);

/// <summary>插件格式读出的一条包记录（进入标准导入管线前）。</summary>
public sealed record PacketImportRecord(
    ReadOnlyMemory<byte> Frame,
    int? LinkType = null,
    DateTimeOffset? Timestamp = null,
    string? SourceTag = null,
    IReadOnlyDictionary<string, string>? Metadata = null);

/// <summary>格式读取参数。</summary>
public sealed record PacketFormatReadLimits(
    int MaxPacketBytes = 262144,
    bool ContinueOnError = true,
    int MaxPackets = 0,
    TimeSpan? PerItemBudget = null);

/// <summary>格式写入参数。</summary>
public sealed record PacketFormatWriteOptions(
    bool IncludePayload = true,
    bool IncludeNotes = false,
    long? SessionId = null,
    IReadOnlyList<long>? PacketIds = null,
    IReadOnlyList<long>? ExchangeIds = null,
    bool DecryptApplicationLayer = false);

/// <summary>格式摘要（列举用）。</summary>
public sealed record PacketFormatDescriptor(
    string FormatId,
    string DisplayName,
    string FileExtension,
    PacketFormatCapabilities Capabilities,
    string Owner = "builtin");

/// <summary>写出的一条包数据。</summary>
public sealed record PacketExportItem(
    long? PacketId = null,
    long? ExchangeId = null,
    ReadOnlyMemory<byte> Frame = default,
    DateTimeOffset? Timestamp = null,
    int LinkType = 1);

/// <summary>包数据格式扩展点（M15 格式中心；内置与插件格式统一实现）。</summary>
public interface IPacketFormat
{
    /// <summary>格式标识（插件格式使用 <c>plugin.&lt;pluginId&gt;.&lt;name&gt;</c>）。</summary>
    string FormatId { get; }

    /// <summary>展示名。</summary>
    string DisplayName { get; }

    /// <summary>文件扩展名（不含点）。</summary>
    string FileExtension { get; }

    /// <summary>能力声明。</summary>
    PacketFormatCapabilities Capabilities { get; }

    /// <summary>按魔数判断是否为本格式。</summary>
    bool CanRead(ReadOnlySpan<byte> magic) => false;

    /// <summary>流式读取。</summary>
    IAsyncEnumerable<PacketImportRecord> ReadAsync(Stream input, PacketFormatReadLimits options, CancellationToken ct = default) =>
        AsyncEnumerable.Empty<PacketImportRecord>();

    /// <summary>流式写出。</summary>
    ValueTask WriteAsync(IAsyncEnumerable<PacketExportItem> items, Stream output, PacketFormatWriteOptions options, CancellationToken ct = default) =>
        ValueTask.CompletedTask;
}

/// <summary>插件可见的格式中心契约（M15）。</summary>
public interface IPacketFormatHub
{
    /// <summary>列出注册格式。</summary>
    IReadOnlyList<PacketFormatDescriptor> List();

    /// <summary>写出指定格式；无权限返回失败（Permission），超出总量上限返回失败。</summary>
    ValueTask<Primitives.Result<int>> SaveAsync(string formatId, PacketFormatWriteOptions options, Stream output, CancellationToken ct = default);

    /// <summary>读取指定格式。</summary>
    IAsyncEnumerable<PacketImportRecord> OpenAsync(string formatId, Stream input, PacketFormatReadLimits options, CancellationToken ct = default);
}

/// <summary>只读异步空序列（Kernel 内部使用，避免依赖 LINQ.Async）。</summary>
internal static class AsyncEnumerable
{
    /// <summary>返回空序列。</summary>
    public static IAsyncEnumerable<T> Empty<T>() => EmptyImpl<T>();

    private static async IAsyncEnumerable<T> EmptyImpl<T>()
    {
        await Task.CompletedTask.ConfigureAwait(false);
        yield break;
    }
}

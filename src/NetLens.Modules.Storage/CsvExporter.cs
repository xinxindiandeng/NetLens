namespace NetLens.Modules.Storage;

using System.Globalization;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>CSV 导出选项：自定义列集合（<c>null</c> 使用默认全部列，列名见 <see cref="CsvExporter.DefaultColumns"/>）。</summary>
public sealed record CsvExporterOptions(IReadOnlyList<string>? Columns = null);

/// <summary>
/// CSV 导出器（M08，<see cref="IExporter"/> 家族）：按 <see cref="PacketRecord.Sequence"/> 顺序输出表头与包元数据行，
/// 含应用归属列（主文档 §21.8；未归属为空）。字段按 RFC 4180 转义，行尾 CRLF，UTF-8 无 BOM。
/// </summary>
public sealed class CsvExporter : IExporter
{
    /// <summary>默认列顺序（sequence 居首；归属列与 JSON 字段同名）。</summary>
    public static readonly IReadOnlyList<string> DefaultColumns =
    [
        "sequence", "time", "src", "dst", "transport", "top_protocol", "application",
        "length", "original_length", "direction", "flow_id", "verdict",
        "app_id", "app_name", "pid", "instance", "source", "confidence", "state", "logical_app_id",
    ];

    private static readonly HashSet<string> KnownColumns = new(DefaultColumns, StringComparer.Ordinal);

    private readonly ISessionStore _store;
    private readonly IReadOnlyList<string> _columns;

    /// <summary>构造 CSV 导出器；列名非法时抛出 <see cref="ArgumentException"/>。</summary>
    public CsvExporter(ISessionStore store, CsvExporterOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        var columns = options?.Columns is { Count: > 0 } custom ? custom : DefaultColumns;
        foreach (var column in columns)
        {
            if (!KnownColumns.Contains(column))
            {
                throw new ArgumentException($"未知的 CSV 导出列：{column}。", nameof(options));
            }
        }

        _columns = [.. columns];
    }

    /// <inheritdoc />
    public string Id => "csv";

    /// <inheritdoc />
    public string DisplayName => "CSV Packet List";

    /// <inheritdoc />
    public string FileExtension => ".csv";

    /// <inheritdoc />
    public async ValueTask ExportAsync(ExportRequest request, Stream output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        var filter = request.PacketIds is { Count: > 0 } ids ? new HashSet<long>(ids) : null;
        await using var writer = new StreamWriter(output, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), 64 * 1024, leaveOpen: true);
        await writer.WriteAsync(string.Join(',', _columns) + "\r\n").ConfigureAwait(false);

        long? after = null;
        while (true)
        {
            var scanned = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(request.SessionId, after, PacketQuery.MaxLimit), ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                after = packet.Sequence;
                scanned++;
                if (filter is not null && !filter.Contains(packet.Id))
                {
                    continue;
                }

                var fields = new string[_columns.Count];
                for (var i = 0; i < _columns.Count; i++)
                {
                    fields[i] = Escape(FieldValue(packet, _columns[i]));
                }

                await writer.WriteAsync(string.Join(',', fields) + "\r\n").ConfigureAwait(false);
            }

            if (scanned < PacketQuery.MaxLimit)
            {
                break;
            }
        }

        await writer.FlushAsync(ct).ConfigureAwait(false);
    }

    private static string FieldValue(PacketRecord packet, string column) => column switch
    {
        "sequence" => packet.Sequence.ToString(CultureInfo.InvariantCulture),
        "time" => PacketExportFields.Timestamp(packet.Timestamp),
        "src" => PacketExportFields.Endpoint(packet.FlowKey, source: true),
        "dst" => PacketExportFields.Endpoint(packet.FlowKey, source: false),
        "transport" => packet.FlowKey is { } flow ? PacketExportFields.Protocol(flow.Transport) : string.Empty,
        "top_protocol" => PacketExportFields.Protocol(packet.TopProtocol),
        "application" => PacketExportFields.Protocol(packet.AppProtocol),
        "length" => packet.CapturedLength.ToString(CultureInfo.InvariantCulture),
        "original_length" => packet.OriginalLength.ToString(CultureInfo.InvariantCulture),
        "direction" => PacketExportFields.Direction(packet.Direction),
        "flow_id" => packet.FlowId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        "verdict" => packet.Verdict.ToString().ToLowerInvariant(),
        "app_id" => packet.Ownership?.AppId ?? string.Empty,
        "app_name" => packet.Ownership?.ProcessName ?? string.Empty,
        "pid" => packet.Ownership?.Pid.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        "instance" => packet.Ownership?.Path ?? string.Empty,
        "source" => packet.Ownership?.Source.ToString() ?? string.Empty,
        "confidence" => packet.Ownership?.Confidence.ToString() ?? string.Empty,
        "state" => packet.Ownership is null ? string.Empty : "attributed",
        "logical_app_id" => string.Empty,
        _ => string.Empty,
    };

    private static string Escape(string value)
    {
        if (value.AsSpan().IndexOfAny(",\"\r\n") < 0)
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }
}

namespace NetLens.Modules.Storage;

using System.Text.Encodings.Web;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>
/// JSON 导出器（M08，<see cref="IExporter"/> 家族）：按会话内 <see cref="PacketRecord.Sequence"/> 顺序输出包元数据
/// 与归属列（应用归属仅实时路径存在，未归属输出 <c>null</c>；不持久化原始字节）。
/// </summary>
public sealed class JsonExporter : IExporter
{
    /// <summary>导出结构标识（供下游脚本判定格式版本）。</summary>
    public const string FormatId = "netlens.packets/1";

    private readonly ISessionStore _store;

    /// <summary>构造 JSON 导出器。</summary>
    public JsonExporter(ISessionStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <inheritdoc />
    public string Id => "json";

    /// <inheritdoc />
    public string DisplayName => "JSON Packet List";

    /// <inheritdoc />
    public string FileExtension => ".json";

    /// <inheritdoc />
    public async ValueTask ExportAsync(ExportRequest request, Stream output, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(output);
        var filter = request.PacketIds is { Count: > 0 } ids ? new HashSet<long>(ids) : null;
        using var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        writer.WriteStartObject();
        writer.WriteString("format", FormatId);
        writer.WriteNumber("sessionId", request.SessionId);
        writer.WriteStartArray("packets");
        var count = 0;
        await foreach (var packet in EnumerateAsync(request.SessionId, filter, ct).ConfigureAwait(false))
        {
            WritePacket(writer, packet);
            count++;
        }

        writer.WriteEndArray();
        writer.WriteNumber("packetCount", count);
        writer.WriteEndObject();
        await writer.FlushAsync(ct).ConfigureAwait(false);
    }

    private async IAsyncEnumerable<PacketRecord> EnumerateAsync(long sessionId, HashSet<long>? filter, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        long? after = null;
        while (true)
        {
            var scanned = 0;
            await foreach (var packet in _store.QueryPacketsAsync(new PacketQuery(sessionId, after, PacketQuery.MaxLimit), ct).ConfigureAwait(false))
            {
                ct.ThrowIfCancellationRequested();
                after = packet.Sequence;
                scanned++;
                if (filter is null || filter.Contains(packet.Id))
                {
                    yield return packet;
                }
            }

            if (scanned < PacketQuery.MaxLimit)
            {
                yield break;
            }
        }
    }

    private static void WritePacket(Utf8JsonWriter writer, PacketRecord packet)
    {
        writer.WriteStartObject();
        writer.WriteNumber("id", packet.Id);
        writer.WriteNumber("sequence", packet.Sequence);
        writer.WriteString("time", PacketExportFields.Timestamp(packet.Timestamp));
        writer.WriteString("src", PacketExportFields.Endpoint(packet.FlowKey, source: true));
        writer.WriteString("dst", PacketExportFields.Endpoint(packet.FlowKey, source: false));
        writer.WriteString("topProtocol", PacketExportFields.Protocol(packet.TopProtocol));
        writer.WriteString("application", PacketExportFields.Protocol(packet.AppProtocol));
        writer.WriteNumber("length", packet.CapturedLength);
        writer.WriteNumber("originalLength", packet.OriginalLength);
        writer.WriteString("direction", PacketExportFields.Direction(packet.Direction));
        WriteNullableNumber(writer, "flowId", packet.FlowId);
        writer.WriteString("verdict", packet.Verdict.ToString().ToLowerInvariant());
        writer.WriteNumber("expertCount", packet.Experts.Count);

        // 归属列（主文档 §21.8）：CSV/JSON 恒带列，未归属输出 null。
        var owner = packet.Ownership;
        WriteNullableString(writer, "appId", owner?.AppId);
        WriteNullableString(writer, "appName", owner?.ProcessName);
        if (owner is null)
        {
            writer.WriteNull("pid");
            writer.WriteNull("instance");
            writer.WriteNull("source");
            writer.WriteNull("confidence");
            writer.WriteNull("state");
        }
        else
        {
            writer.WriteNumber("pid", owner.Pid);
            WriteNullableString(writer, "instance", owner.Path);
            writer.WriteString("source", owner.Source.ToString());
            writer.WriteString("confidence", owner.Confidence.ToString());
            writer.WriteString("state", "attributed");
        }

        writer.WriteNull("logicalAppId");
        writer.WriteEndObject();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    private static void WriteNullableNumber(Utf8JsonWriter writer, string name, long? value)
    {
        if (value is { } number)
        {
            writer.WriteNumber(name, number);
        }
        else
        {
            writer.WriteNull(name);
        }
    }
}

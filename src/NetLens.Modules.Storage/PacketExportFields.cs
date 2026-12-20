namespace NetLens.Modules.Storage;

using System.Globalization;
using NetLens.Kernel.Models;

/// <summary>结构化导出（JSON/CSV）共用的包字段文本化规则：协议名、端点、时间、方向与结论。</summary>
internal static class PacketExportFields
{
    /// <summary>时间戳统一输出为 UTC ISO 8601（往返格式）。</summary>
    public static string Timestamp(DateTimeOffset value) => value.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);

    /// <summary>协议枚举转导出用小写名（HTTP 系列特判为常见写法）。</summary>
    public static string Protocol(ProtocolId id) => id switch
    {
        ProtocolId.Http1 => "http",
        ProtocolId.Http2 => "http2",
        ProtocolId.Http3 => "http3",
        _ => id.ToString().ToLowerInvariant(),
    };

    /// <summary>取流键的源端（<paramref name="source"/> 为 true）或目的端 <c>ip:port</c>；无流键返回空串。</summary>
    public static string Endpoint(FlowKey? key, bool source)
    {
        if (key is not { } flow)
        {
            return string.Empty;
        }

        var address = source ? flow.Src : flow.Dst;
        var port = source ? flow.SrcPort : flow.DstPort;
        return $"{address}:{port.ToString(CultureInfo.InvariantCulture)}";
    }

    /// <summary>方向枚举转小写名。</summary>
    public static string Direction(PacketDirection direction) => direction.ToString().ToLowerInvariant();
}

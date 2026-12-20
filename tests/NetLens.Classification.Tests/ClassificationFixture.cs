namespace NetLens.Classification.Tests;

using System.Net;
using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>分类测试夹具：构造最小包记录、解析结果与负载样本。</summary>
internal static class ClassificationFixture
{
    public static readonly DateTimeOffset Epoch = new(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);

    public static PacketRecord Packet(
        ProtocolId top,
        ProtocolId app,
        ushort srcPort = 12345,
        ushort dstPort = 80,
        ProtocolId transport = ProtocolId.Tcp,
        bool hasExpert = false)
    {
        var key = new FlowKey(transport, IPAddress.Parse("10.0.0.1"), srcPort, IPAddress.Parse("10.0.0.2"), dstPort);
        return new PacketRecord
        {
            Id = 1,
            Sequence = 1,
            TopProtocol = top,
            AppProtocol = app,
            FlowKey = key,
            CapturedLength = 128,
            OriginalLength = 128,
            Timestamp = Epoch,
            Experts = hasExpert ? [new ExpertInfo("test.expert", "test", ExpertSeverity.Warn, "测试专家")] : Array.Empty<ExpertInfo>(),
        };
    }

    public static ClassificationInput Input(PacketRecord packet, byte[]? payload = null, DissectedPacket? dissection = null) =>
        new(packet, dissection, null, payload ?? Array.Empty<byte>());

    public static ClassificationInput Input(PacketRecord packet, string payload, DissectedPacket? dissection = null) =>
        new(packet, dissection, null, Encoding.ASCII.GetBytes(payload));

    public static DissectedPacket Dissection(ProtocolId top, params ProtocolNode[] nodes)
    {
        var layers = new Dictionary<string, ProtocolNode>(StringComparer.Ordinal);
        foreach (var node in nodes)
        {
            layers.TryAdd(node.FilterName, node);
        }

        var root = nodes.Length == 0 ? new ProtocolNode(top, "unknown", "未知", 0, 0) : nodes[0];
        return new DissectedPacket(1, top, root, layers, 0, 0, DissectionOutcome.Complete);
    }

    public static ProtocolNode HttpNode(string? contentType = null)
    {
        var fields = new List<FieldNode>();
        if (contentType is not null)
        {
            fields.Add(new FieldNode("http.content_type", "Content-Type", 0, contentType.Length, FieldType.String, contentType, contentType));
        }

        return new ProtocolNode(ProtocolId.Http1, "http", "HTTP", 0, 0, "GET / HTTP/1.1", fields);
    }
}

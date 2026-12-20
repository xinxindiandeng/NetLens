namespace NetLens.Modules.Classification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>协议分类器（Order=10）：按应用/顶层协议归类。</summary>
public sealed class ProtocolClassifier : IClassifier
{
    /// <inheritdoc />
    public string Id => "protocol";

    /// <inheritdoc />
    public int Order => 10;

    /// <inheritdoc />
    public ValueTask<ClassificationContribution> ClassifyAsync(ClassificationInput input, CancellationToken ct)
    {
        var protocol = input.Packet.AppProtocol != ProtocolId.Unknown ? input.Packet.AppProtocol : input.Packet.TopProtocol;
        var (category, confidence) = Map(protocol);
        if (category is null)
        {
            return ValueTask.FromResult(ClassificationContribution.None);
        }

        var source = input.Packet.AppProtocol != ProtocolId.Unknown ? "应用协议" : "顶层协议";
        return ValueTask.FromResult(new ClassificationContribution(
            Category: category,
            Confidence: confidence,
            Evidence: $"{source} {protocol}"));
    }

    private static (string? Category, double Confidence) Map(ProtocolId protocol) => protocol switch
    {
        ProtocolId.Http1 or ProtocolId.Http2 or ProtocolId.Http3 or ProtocolId.WebSocket or ProtocolId.Sse or ProtocolId.Grpc
            => (ClassificationCategories.Web, 0.9),
        ProtocolId.Dns => (ClassificationCategories.Dns, 0.95),
        ProtocolId.Arp or ProtocolId.Icmp or ProtocolId.Icmpv6 => (ClassificationCategories.NetworkControl, 0.85),
        ProtocolId.Tcp or ProtocolId.Udp or ProtocolId.Sctp => (ClassificationCategories.Transport, 0.4),
        _ => (null, 0),
    };
}

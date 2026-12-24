namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>TURN 解析器（RFC 5766）：Allocate / Refresh / Send / Data / CreatePermission / ChannelBind 消息。</summary>
public sealed class TurnDissector : IDissector
{
    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Turn;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Traversal Using Relays around NAT", "turn", ProtocolLayer.Application, 70, DefaultPorts: [3478, 5349]);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => StunMessageParser.LooksLike(context.Slice);

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context) =>
        DissectionResult.Terminal(StunMessageParser.Parse(context.Slice, context.Offset, ProtocolId.Turn, "turn", "Traversal Using Relays around NAT"));
}

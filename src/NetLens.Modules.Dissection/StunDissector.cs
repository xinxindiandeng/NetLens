namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>STUN 解析器（RFC 5389）：Binding 请求/响应、事务 ID、地址与 ICE 属性。</summary>
public sealed class StunDissector : IDissector
{
    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Stun;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Session Traversal Utilities for NAT", "stun", ProtocolLayer.Application, 70, DefaultPorts: [3478, 5349]);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => StunMessageParser.LooksLike(context.Slice);

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context) =>
        DissectionResult.Terminal(StunMessageParser.Parse(context.Slice, context.Offset, ProtocolId.Stun, "stun", "Session Traversal Utilities for NAT"));
}

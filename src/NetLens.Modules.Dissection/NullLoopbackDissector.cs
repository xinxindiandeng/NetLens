namespace NetLens.Modules.Dissection;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>BSD loopback（DLT_NULL）4 字节地址族头解析器。</summary>
public sealed class NullLoopbackDissector : IDissector
{
    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.NullLoopback;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Null/Loopback", "null", ProtocolLayer.Link, 10);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) => context.Length >= 4;

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var family = new ByteReader(context.Slice).ReadU32LE();
        var next = family == 2 ? ProtocolId.Ipv4 : IsIpv6Family(family) ? ProtocolId.Ipv6 : ProtocolId.Unknown;
        var fields = new List<FieldNode>(1)
        {
            new("null.family", "地址族", context.Offset, 4, FieldType.UInt32, family, family.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };
        var summary = $"Family {family} ({DissectionFormat.ProtocolShortName(next)})";
        var node = new ProtocolNode(ProtocolId.NullLoopback, "null", "Null/Loopback", context.Offset, context.Length, summary, fields);
        return new DissectionResult(node, next, context.Offset + 4, context.Length - 4);
    }

    private static bool IsIpv6Family(uint family) => family is 10 or 23 or 24 or 28 or 30;
}

namespace NetLens.Modules.Dissection;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>DNS 解析器：报文头 + 首个问题（QNAME 压缩指针安全解析）。</summary>
public sealed class DnsDissector : IDissector
{
    private const int HeaderLength = 12;
    private const int MaxNameJumps = 8;

    /// <inheritdoc />
    public ProtocolId Protocol => ProtocolId.Dns;

    /// <inheritdoc />
    public DissectorMetadata Metadata { get; } = new("Domain Name System", "dns", ProtocolLayer.Application, 80, DefaultPorts: [53]);

    /// <inheritdoc />
    public bool CanDissect(in DissectionContext context) =>
        context.Length >= HeaderLength && (TransportFormat.IsDnsPort(context.SrcPort ?? 0) || TransportFormat.IsDnsPort(context.DstPort ?? 0));

    /// <inheritdoc />
    public DissectionResult Dissect(in DissectionContext context)
    {
        var slice = context.Slice;
        var reader = new ByteReader(slice);
        var id = reader.ReadU16BE();
        var flags = reader.ReadU16BE();
        var questionCount = reader.ReadU16BE();
        var answerCount = reader.ReadU16BE();
        var authorityCount = reader.ReadU16BE();
        var additionalCount = reader.ReadU16BE();

        var isResponse = (flags & 0x8000) != 0;
        var fields = new List<FieldNode>(7)
        {
            new("dns.id", "事务 ID", context.Offset, 2, FieldType.UInt16, id, $"0x{id:x4}"),
            new("dns.flags", "标志", context.Offset + 2, 2, FieldType.UInt16, flags, $"0x{flags:x4}"),
            new("dns.flags.response", "响应", context.Offset + 2, 2, FieldType.Boolean, isResponse, isResponse ? "是" : "否"),
            new("dns.count.queries", "问题数", context.Offset + 4, 2, FieldType.UInt16, questionCount, questionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("dns.count.answers", "回答数", context.Offset + 6, 2, FieldType.UInt16, answerCount, answerCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("dns.count.auth_rr", "授权记录数", context.Offset + 8, 2, FieldType.UInt16, authorityCount, authorityCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new("dns.count.add_rr", "附加记录数", context.Offset + 10, 2, FieldType.UInt16, additionalCount, additionalCount.ToString(System.Globalization.CultureInfo.InvariantCulture)),
        };

        var questionName = TryReadFirstQuestion(slice, context.Offset, questionCount, fields);
        var kind = isResponse ? "response" : "query";
        var summary = string.IsNullOrEmpty(questionName)
            ? $"Standard query {kind} 0x{id:x4}"
            : $"Standard query {kind} 0x{id:x4} {questionName}";
        var node = new ProtocolNode(ProtocolId.Dns, "dns", "Domain Name System", context.Offset, context.Length, summary, fields);
        return DissectionResult.Terminal(node);
    }

    private static string TryReadFirstQuestion(ReadOnlySpan<byte> slice, int absoluteOffset, ushort questionCount, List<FieldNode> fields)
    {
        if (questionCount == 0)
        {
            return string.Empty;
        }

        var offset = HeaderLength;
        if (offset >= slice.Length)
        {
            return string.Empty;
        }

        var name = ReadName(slice, offset, out var afterName);
        if (afterName + 4 > slice.Length)
        {
            return name;
        }

        var type = (ushort)((slice[afterName] << 8) | slice[afterName + 1]);
        var qclass = (ushort)((slice[afterName + 2] << 8) | slice[afterName + 3]);
        var typeName = TypeName(type);
        fields.Add(new FieldNode("dns.qry.name", "查询名", absoluteOffset + offset, name.Length + 2, FieldType.String, name, name));
        fields.Add(new FieldNode("dns.qry.type", "查询类型", absoluteOffset + afterName, 2, FieldType.UInt16, type, $"{typeName} ({type})"));
        fields.Add(new FieldNode("dns.qry.class", "查询类", absoluteOffset + afterName + 2, 2, FieldType.UInt16, qclass, qclass == 1 ? "IN (1)" : qclass.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return name.Length > 0 ? $"{typeName} {name}" : string.Empty;
    }

    private static string ReadName(ReadOnlySpan<byte> data, int start, out int nextOffset)
    {
        var builder = new StringBuilder(64);
        var offset = start;
        var jumped = false;
        var jumps = 0;
        nextOffset = start;

        while (offset < data.Length)
        {
            var length = data[offset];
            if (length == 0)
            {
                if (!jumped)
                {
                    nextOffset = offset + 1;
                }

                break;
            }

            if ((length & 0xC0) == 0xC0)
            {
                if (offset + 1 >= data.Length || ++jumps > MaxNameJumps)
                {
                    break;
                }

                var pointer = ((length & 0x3F) << 8) | data[offset + 1];
                if (!jumped)
                {
                    nextOffset = offset + 2;
                    jumped = true;
                }

                offset = pointer;
                continue;
            }

            if (offset + 1 + length > data.Length)
            {
                break;
            }

            if (builder.Length > 0)
            {
                builder.Append('.');
            }

            builder.Append(Encoding.ASCII.GetString(data.Slice(offset + 1, length)));
            offset += 1 + length;
            if (!jumped)
            {
                nextOffset = offset;
            }
        }

        return builder.ToString();
    }

    private static string TypeName(ushort type) => type switch
    {
        1 => "A",
        2 => "NS",
        5 => "CNAME",
        12 => "PTR",
        15 => "MX",
        16 => "TXT",
        28 => "AAAA",
        33 => "SRV",
        65 => "HTTPS",
        255 => "ANY",
        _ => $"TYPE{type}",
    };
}

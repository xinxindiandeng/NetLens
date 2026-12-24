namespace NetLens.Modules.Dissection;

using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Text;
using NetLens.Kernel.Models;

/// <summary>
/// STUN/TURN 消息解析（RFC 5389 / RFC 5766）：头部、方法/类型、事务 ID、常用属性（地址类属性含 XOR 还原）。
/// ponytail: 不校验 MESSAGE-INTEGRITY/FINGERPRINT（需要密钥或仅校验完整性，展示原值即可）。
/// </summary>
internal static class StunMessageParser
{
    public const int HeaderLength = 20;
    private const uint MagicCookie = 0x2112A442;
    private const int MaxAttributes = 32;
    private static readonly byte[] Ipv6XorSalt = [0x21, 0x12, 0xA4, 0x42];

    private static readonly Dictionary<ushort, string> AttributeNames = new()
    {
        [0x0001] = "MAPPED-ADDRESS",
        [0x0006] = "USERNAME",
        [0x0008] = "MESSAGE-INTEGRITY",
        [0x0009] = "ERROR-CODE",
        [0x000A] = "UNKNOWN-ATTRIBUTES",
        [0x000C] = "CHANNEL-NUMBER",
        [0x000D] = "LIFETIME",
        [0x0012] = "XOR-PEER-ADDRESS",
        [0x0013] = "DATA",
        [0x0014] = "REALM",
        [0x0015] = "NONCE",
        [0x0019] = "REQUESTED-TRANSPORT",
        [0x0020] = "XOR-MAPPED-ADDRESS",
        [0x0024] = "PRIORITY",
        [0x0025] = "USE-CANDIDATE",
        [0x8022] = "SOFTWARE",
        [0x8023] = "ALTERNATE-SERVER",
        [0x8028] = "FINGERPRINT",
        [0x8029] = "ICE-CONTROLLED",
        [0x802A] = "ICE-CONTROLLING",
    };

    private static readonly Dictionary<int, string> MethodNames = new()
    {
        [0x001] = "Binding",
        [0x003] = "Allocate",
        [0x004] = "Refresh",
        [0x006] = "Send",
        [0x007] = "Data",
        [0x008] = "CreatePermission",
        [0x009] = "ChannelBind",
    };

    /// <summary>载荷是否是 STUN/TURN 消息（魔数校验，端口不参与）。</summary>
    public static bool LooksLike(ReadOnlySpan<byte> payload) =>
        payload.Length >= HeaderLength &&
        (payload[0] & 0xC0) == 0 &&
        BinaryPrimitives.ReadUInt32BigEndian(payload[4..8]) == MagicCookie;

    /// <summary>TURN 方法（Allocate/Refresh/Send/Data/CreatePermission/ChannelBind）；否则视为 STUN。</summary>
    public static ProtocolId Classify(ReadOnlySpan<byte> payload) => IsTurnMethod(Method(payload)) ? ProtocolId.Turn : ProtocolId.Stun;

    /// <summary>解析整条消息，产出协议树节点（不含子节点）。</summary>
    public static ProtocolNode Parse(ReadOnlySpan<byte> payload, int offset, ProtocolId id, string filterName, string displayName)
    {
        var rawType = BinaryPrimitives.ReadUInt16BigEndian(payload);
        var method = Method(payload);
        var @class = Class(payload);
        var methodName = MethodNames.GetValueOrDefault(method, $"Method 0x{method:x3}");
        var className = @class switch { 0 => "Request", 1 => "Indication", 2 => "Success", 3 => "Error", _ => "Unknown" };
        var transactionId = Convert.ToHexString(payload[8..HeaderLength]).ToLowerInvariant();

        var fields = new List<FieldNode>(12)
        {
            new("stun.type", "类型", offset, 2, FieldType.UInt16, rawType, $"0x{rawType:x4}"),
            new("stun.method", "方法", offset, 2, FieldType.String, methodName, methodName),
            new("stun.class", "类别", offset, 2, FieldType.String, className, className),
            new("stun.transaction_id", "事务 ID", offset + 8, 12, FieldType.String, transactionId, transactionId),
        };

        var summaryParts = new List<string>(8) { methodName, className };
        var body = payload[HeaderLength..];
        var declaredLength = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(payload[2..4]), body.Length);
        var pos = 0;
        var parsed = 0;
        while (pos + 4 <= declaredLength && parsed < MaxAttributes)
        {
            var attrType = BinaryPrimitives.ReadUInt16BigEndian(body[pos..]);
            var attrLength = BinaryPrimitives.ReadUInt16BigEndian(body[(pos + 2)..]);
            if (pos + 4 + attrLength > declaredLength)
            {
                break;
            }

            var value = body.Slice(pos + 4, attrLength);
            var name = AttributeNames.GetValueOrDefault(attrType, $"0x{attrType:x4}");
            fields.Add(new FieldNode("stun.attribute", "属性", offset + HeaderLength + pos, 4 + attrLength, FieldType.String, name, name));
            AppendValueFields(fields, attrType, value, offset + HeaderLength + pos + 4, payload[8..HeaderLength], summaryParts);
            pos += 4 + attrLength + ((4 - (attrLength & 3)) & 3);
            parsed++;
        }

        var summary = string.Join(' ', summaryParts);
        return new ProtocolNode(id, filterName, displayName, offset, HeaderLength + declaredLength, summary, fields);
    }

    private static void AppendValueFields(List<FieldNode> fields, ushort attrType, ReadOnlySpan<byte> value, int offset, ReadOnlySpan<byte> transactionId, List<string> summaryParts)
    {
        switch (attrType)
        {
            case 0x0001:
            case 0x0012:
            case 0x0020:
                if (TryReadAddress(value, attrType != 0x0001, transactionId, out var address, out var port))
                {
                    var filter = attrType switch
                    {
                        0x0001 => "stun.mapped_address",
                        0x0012 => "stun.xor_peer_address",
                        _ => "stun.xor_mapped_address",
                    };
                    var endpoint = new IPEndPoint(address, port).ToString();
                    fields.Add(new FieldNode(filter, "地址", offset, value.Length, FieldType.String, endpoint, endpoint));
                    summaryParts.Add(endpoint);
                }

                break;
            case 0x0009:
                if (value.Length >= 4)
                {
                    var code = 100 * (value[2] & 0x07) + value[3];
                    var reason = value.Length > 4 ? Encoding.UTF8.GetString(value[4..]) : string.Empty;
                    fields.Add(new FieldNode("stun.error_code", "错误码", offset, 4, FieldType.UInt16, code, code.ToString(CultureInfo.InvariantCulture)));
                    if (reason.Length > 0)
                    {
                        fields.Add(new FieldNode("stun.error_reason", "错误原因", offset + 4, value.Length - 4, FieldType.String, reason, reason));
                    }
                }

                break;
            case 0x0006:
            case 0x0014:
            case 0x0015:
            case 0x8022:
            case 0x0019:
            case 0x000C:
            case 0x000D:
                var text = attrType switch
                {
                    0x000C when value.Length >= 4 => $"0x{BinaryPrimitives.ReadUInt16BigEndian(value):x4}",
                    0x000D when value.Length >= 4 => $"{BinaryPrimitives.ReadUInt32BigEndian(value)} s",
                    0x0019 when value.Length >= 1 => value[0] switch { 17 => "UDP (17)", 6 => "TCP (6)", var other => other.ToString(CultureInfo.InvariantCulture) },
                    _ => Encoding.UTF8.GetString(value),
                };
                var filterName = attrType switch
                {
                    0x0006 => "stun.username",
                    0x0014 => "stun.realm",
                    0x0015 => "stun.nonce",
                    0x8022 => "stun.software",
                    0x0019 => "stun.requested_transport",
                    0x000C => "stun.channel_number",
                    _ => "stun.lifetime",
                };
                fields.Add(new FieldNode(filterName, AttributeNames.GetValueOrDefault(attrType, "值"), offset, value.Length, FieldType.String, text, text));
                break;
        }
    }

    private static bool TryReadAddress(ReadOnlySpan<byte> value, bool xor, ReadOnlySpan<byte> transactionId, out IPAddress address, out int port)
    {
        address = IPAddress.None;
        port = 0;
        if (value.Length < 8)
        {
            return false;
        }

        port = BinaryPrimitives.ReadUInt16BigEndian(value[2..4]);
        if (xor)
        {
            port ^= 0x2112;
        }

        var family = value[1];
        if (family == 0x01 && value.Length >= 8)
        {
            Span<byte> ip = stackalloc byte[4];
            value.Slice(4, 4).CopyTo(ip);
            if (xor)
            {
                var raw = BinaryPrimitives.ReadUInt32BigEndian(ip) ^ MagicCookie;
                BinaryPrimitives.WriteUInt32BigEndian(ip, raw);
            }

            address = new IPAddress(ip);
            return true;
        }

        if (family == 0x02 && value.Length >= 20)
        {
            Span<byte> ip = stackalloc byte[16];
            value.Slice(4, 16).CopyTo(ip);
            for (var i = 0; i < 16; i++)
            {
                // IPv6 的 XOR 键 = magic cookie + 事务 ID（共 16 字节）。
                ip[i] ^= i < 4 ? Ipv6XorSalt[i] : transactionId[i - 4];
            }

            address = new IPAddress(ip);
            return true;
        }

        return false;
    }

    private static int Method(ReadOnlySpan<byte> payload)
    {
        var type = BinaryPrimitives.ReadUInt16BigEndian(payload);
        return (type & 0x000F) | ((type & 0x00E0) >> 5) | ((type & 0x3E00) >> 2);
    }

    private static int Class(ReadOnlySpan<byte> payload)
    {
        var type = BinaryPrimitives.ReadUInt16BigEndian(payload);
        return ((type >> 7) & 0x2) | ((type >> 4) & 0x1);
    }

    private static bool IsTurnMethod(int method) => method is 0x003 or 0x004 or 0x006 or 0x007 or 0x008 or 0x009;
}

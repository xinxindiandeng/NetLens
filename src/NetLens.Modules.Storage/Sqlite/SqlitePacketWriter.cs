namespace NetLens.Modules.Storage.Sqlite;

using Microsoft.Data.Sqlite;
using NetLens.Kernel.Models;

/// <summary>packets 表插入语句与参数绑定。</summary>
internal static class SqlitePacketWriter
{
    private const string InsertSql = """
        INSERT INTO packets (
          session_id, sequence, ts_utc_ns, captured_len, original_len, link_type, interface_id,
          source_kind, direction, is_late, flow_id, verdict, top_protocol, app_protocol,
          flow_transport, flow_src, flow_src_port, flow_dst, flow_dst_port, flow_vlan, flow_iface, flow_bidir,
          experts_json, data)
        VALUES (
          $session, $sequence, $ts, $captured, $original, $link, $iface,
          $source, $direction, $late, $flowId, $verdict, $top, $app,
          $transport, $src, $srcPort, $dst, $dstPort, $vlan, $flowIface, $bidir,
          $experts, $data);
        """;

    /// <summary>插入一条包记录（不分配 Id，由 SQLite 自增）。</summary>
    public static void Insert(SqliteConnection connection, SqliteTransaction transaction, long sessionId, PacketRecord packet)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InsertSql;
        command.Parameters.AddWithValue("$session", sessionId);
        command.Parameters.AddWithValue("$sequence", packet.Sequence);
        command.Parameters.AddWithValue("$ts", SqliteValueConverters.ToNanos(packet.Timestamp));
        command.Parameters.AddWithValue("$captured", packet.CapturedLength);
        command.Parameters.AddWithValue("$original", packet.OriginalLength);
        command.Parameters.AddWithValue("$link", packet.LinkType);
        command.Parameters.AddWithValue("$iface", packet.Buffer?.InterfaceId ?? 0);
        command.Parameters.AddWithValue("$source", (int)packet.SourceKind);
        command.Parameters.AddWithValue("$direction", (int)packet.Direction);
        command.Parameters.AddWithValue("$late", packet.IsLateArrival ? 1 : 0);
        command.Parameters.AddWithValue("$flowId", (object?)packet.FlowId ?? DBNull.Value);
        command.Parameters.AddWithValue("$verdict", (int)packet.Verdict);
        command.Parameters.AddWithValue("$top", (int)packet.TopProtocol);
        command.Parameters.AddWithValue("$app", (int)packet.AppProtocol);
        BindFlow(command, packet.FlowKey);
        command.Parameters.AddWithValue("$experts", (object?)SqliteValueConverters.SerializeExperts(packet.Experts) ?? DBNull.Value);
        command.Parameters.AddWithValue("$data", packet.Buffer?.Memory.ToArray() ?? Array.Empty<byte>());
        command.ExecuteNonQuery();
    }

    private static void BindFlow(SqliteCommand command, FlowKey? flow)
    {
        if (flow is null)
        {
            command.Parameters.AddWithValue("$transport", DBNull.Value);
            command.Parameters.AddWithValue("$src", DBNull.Value);
            command.Parameters.AddWithValue("$srcPort", DBNull.Value);
            command.Parameters.AddWithValue("$dst", DBNull.Value);
            command.Parameters.AddWithValue("$dstPort", DBNull.Value);
            command.Parameters.AddWithValue("$vlan", DBNull.Value);
            command.Parameters.AddWithValue("$flowIface", DBNull.Value);
            command.Parameters.AddWithValue("$bidir", DBNull.Value);
            return;
        }

        var key = flow.Value;
        command.Parameters.AddWithValue("$transport", (int)key.Transport);
        command.Parameters.AddWithValue("$src", key.Src.ToString());
        command.Parameters.AddWithValue("$srcPort", key.SrcPort);
        command.Parameters.AddWithValue("$dst", key.Dst.ToString());
        command.Parameters.AddWithValue("$dstPort", key.DstPort);
        command.Parameters.AddWithValue("$vlan", key.VlanId);
        command.Parameters.AddWithValue("$flowIface", key.InterfaceId);
        command.Parameters.AddWithValue("$bidir", key.Bidirectional ? 1 : 0);
    }
}

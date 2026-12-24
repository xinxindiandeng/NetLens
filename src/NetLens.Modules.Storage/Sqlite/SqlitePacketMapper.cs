namespace NetLens.Modules.Storage.Sqlite;

using System.Net;
using Microsoft.Data.Sqlite;
using NetLens.Kernel.Models;

/// <summary>SQLite 行 ↔ 内核模型映射（列序与 SQL 常量保持一致）。</summary>
internal static class SqlitePacketMapper
{
    /// <summary>sessions 表查询列。</summary>
    public const string SessionColumns =
        "session_id, name, mode, source_kind, source_file, started_at_ns, ended_at_ns, state, packet_count, byte_count";

    /// <summary>packets 表查询列（data 位于索引 24；归属列追加在末尾以保持既有列序稳定）。</summary>
    public const string PacketColumns =
        "packet_id, session_id, sequence, ts_utc_ns, captured_len, original_len, link_type, interface_id, " +
        "source_kind, direction, is_late, flow_id, verdict, top_protocol, app_protocol, flow_transport, " +
        "flow_src, flow_src_port, flow_dst, flow_dst_port, flow_vlan, flow_iface, flow_bidir, experts_json, data, " +
        "owner_app_id, owner_process, owner_pid, owner_path, owner_source, owner_confidence";

    /// <summary>data 列索引。</summary>
    public const int DataOrdinal = 24;

    /// <summary>读取会话行。</summary>
    public static SessionInfo ReadSession(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.GetString(1),
        (CaptureMode)reader.GetInt32(2),
        (CaptureSourceKind)reader.GetInt32(3),
        SqliteValueConverters.FromNanos(reader.GetInt64(5)),
        reader.IsDBNull(6) ? null : SqliteValueConverters.FromNanos(reader.GetInt64(6)),
        (SessionState)reader.GetInt32(7),
        reader.GetInt64(8),
        reader.GetInt64(9),
        reader.IsDBNull(4) ? null : reader.GetString(4));

    /// <summary>读取包行并关联已租用的缓冲。</summary>
    public static PacketRecord ReadPacket(SqliteDataReader reader, PacketBuffer buffer) => new()
    {
        Id = reader.GetInt64(0),
        SessionId = reader.GetInt64(1),
        Sequence = reader.GetInt64(2),
        Buffer = buffer,
        Timestamp = SqliteValueConverters.FromNanos(reader.GetInt64(3)),
        CapturedLength = reader.GetInt32(4),
        OriginalLength = reader.GetInt32(5),
        LinkType = reader.GetInt32(6),
        SourceKind = (CaptureSourceKind)reader.GetInt32(8),
        Direction = (PacketDirection)reader.GetInt32(9),
        IsLateArrival = reader.GetInt32(10) != 0,
        FlowId = reader.IsDBNull(11) ? null : reader.GetInt64(11),
        Verdict = (PacketVerdict)reader.GetInt32(12),
        TopProtocol = (ProtocolId)reader.GetInt32(13),
        AppProtocol = (ProtocolId)reader.GetInt32(14),
        FlowKey = ReadFlowKey(reader),
        Experts = SqliteValueConverters.DeserializeExperts(reader.IsDBNull(23) ? null : reader.GetString(23)),
        Ownership = ReadOwnership(reader),
    };

    private static PacketOwnership? ReadOwnership(SqliteDataReader reader)
    {
        if (reader.IsDBNull(25))
        {
            return null;
        }

        return new PacketOwnership(
            AppId: reader.GetString(25),
            ProcessName: reader.IsDBNull(26) ? string.Empty : reader.GetString(26),
            Pid: reader.IsDBNull(27) ? 0 : reader.GetInt32(27),
            Path: reader.IsDBNull(28) ? null : reader.GetString(28),
            Source: reader.IsDBNull(29) ? AppAttributionSource.Unknown : (AppAttributionSource)reader.GetInt32(29),
            Confidence: reader.IsDBNull(30) ? AttributionConfidence.Unknown : (AttributionConfidence)reader.GetInt32(30));
    }

    private static FlowKey? ReadFlowKey(SqliteDataReader reader)
    {
        if (reader.IsDBNull(15))
        {
            return null;
        }

        return new FlowKey(
            (ProtocolId)reader.GetInt32(15),
            IPAddress.Parse(reader.GetString(16)),
            reader.GetInt32(17),
            IPAddress.Parse(reader.GetString(18)),
            reader.GetInt32(19),
            reader.IsDBNull(21) ? 0 : reader.GetInt32(21),
            reader.IsDBNull(20) ? 0 : reader.GetInt32(20),
            reader.IsDBNull(22) || reader.GetInt32(22) != 0);
    }
}

namespace NetLens.Modules.Storage.Sqlite;

using Microsoft.Data.Sqlite;

/// <summary>SQLite schema 迁移：创建会话/包表、索引与序号不可变触发器（user_version 递增）。</summary>
public sealed class SqliteSchemaMigrator
{
    /// <summary>当前 schema 版本（PRAGMA user_version）。</summary>
    public const int CurrentVersion = 4;

    /// <summary>v3 新增的包归属列（应用定向抓包汇总/查询的持久化基础；旧库按列是否存在增量补齐）。</summary>
    private static readonly (string Name, string Definition)[] OwnershipColumns =
    [
        ("owner_app_id", "TEXT"),
        ("owner_process", "TEXT"),
        ("owner_pid", "INTEGER"),
        ("owner_path", "TEXT"),
        ("owner_source", "INTEGER"),
        ("owner_confidence", "INTEGER"),
    ];

    private static readonly string[] Statements =
    [
        """
        CREATE TABLE IF NOT EXISTS sessions (
          session_id    INTEGER PRIMARY KEY AUTOINCREMENT,
          name          TEXT NOT NULL,
          mode          INTEGER NOT NULL,
          source_kind   INTEGER NOT NULL,
          source_file   TEXT,
          started_at_ns INTEGER NOT NULL,
          ended_at_ns   INTEGER,
          state         INTEGER NOT NULL,
          packet_count  INTEGER NOT NULL DEFAULT 0,
          byte_count    INTEGER NOT NULL DEFAULT 0
        );
        """,
        """
        CREATE TABLE IF NOT EXISTS packets (
          packet_id      INTEGER PRIMARY KEY AUTOINCREMENT,
          session_id     INTEGER NOT NULL,
          sequence       INTEGER NOT NULL,
          ts_utc_ns      INTEGER NOT NULL,
          captured_len   INTEGER NOT NULL,
          original_len   INTEGER NOT NULL,
          link_type      INTEGER NOT NULL,
          interface_id   INTEGER NOT NULL,
          source_kind    INTEGER NOT NULL,
          direction      INTEGER NOT NULL,
          is_late        INTEGER NOT NULL DEFAULT 0,
          flow_id        INTEGER,
          verdict        INTEGER NOT NULL DEFAULT 0,
          top_protocol   INTEGER NOT NULL DEFAULT 0,
          app_protocol   INTEGER NOT NULL DEFAULT 0,
          flow_transport INTEGER,
          flow_src       TEXT,
          flow_src_port  INTEGER,
          flow_dst       TEXT,
          flow_dst_port  INTEGER,
          flow_vlan      INTEGER,
          flow_iface     INTEGER,
          flow_bidir     INTEGER,
          experts_json   TEXT,
          data           BLOB NOT NULL,
          owner_app_id      TEXT,
          owner_process     TEXT,
          owner_pid         INTEGER,
          owner_path        TEXT,
          owner_source      INTEGER,
          owner_confidence  INTEGER,
          UNIQUE(session_id, sequence),
          FOREIGN KEY(session_id) REFERENCES sessions(session_id) ON DELETE CASCADE
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_packets_session_seq ON packets(session_id, sequence);",
        "CREATE INDEX IF NOT EXISTS ix_packets_session_flow ON packets(session_id, flow_id, sequence);",
        """
        CREATE TRIGGER IF NOT EXISTS trg_packets_sequence_immutable
        BEFORE UPDATE OF sequence ON packets
        WHEN NEW.sequence <> OLD.sequence
        BEGIN
          SELECT RAISE(ABORT, 'packets.sequence is immutable');
        END;
        """,
        // v2：选区备注（§24.2（11））——只存锚点与用户文本，随包级联删除
        """
        CREATE TABLE IF NOT EXISTS packet_notes (
          note_id       INTEGER PRIMARY KEY AUTOINCREMENT,
          packet_id     INTEGER NOT NULL,
          source        INTEGER NOT NULL,
          byte_offset   INTEGER NOT NULL,
          byte_length   INTEGER NOT NULL,
          text          TEXT NOT NULL,
          created_at_ns INTEGER NOT NULL,
          FOREIGN KEY(packet_id) REFERENCES packets(packet_id) ON DELETE CASCADE
        );
        """,
        "CREATE INDEX IF NOT EXISTS ix_packet_notes_packet_source ON packet_notes(packet_id, source, byte_offset);",
        // v4：包书签（F59）——按包主键唯一记录，随包级联删除
        """
        CREATE TABLE IF NOT EXISTS packet_bookmarks (
          packet_id     INTEGER PRIMARY KEY,
          created_at_ns INTEGER NOT NULL,
          FOREIGN KEY(packet_id) REFERENCES packets(packet_id) ON DELETE CASCADE
        );
        """,
    ];

    /// <summary>执行迁移（幂等）；返回迁移后的 schema 版本。</summary>
    public static int Migrate(SqliteConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var current = ReadUserVersion(connection);
        if (current >= CurrentVersion)
        {
            return current;
        }

        using var transaction = connection.BeginTransaction();
        foreach (var sql in Statements)
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }

        // v2 → v3：旧库的 packets 表已存在，CREATE TABLE IF NOT EXISTS 不会补列，按 PRAGMA table_info 增量 ALTER。
        EnsureOwnershipColumns(connection, transaction);

        using (var version = connection.CreateCommand())
        {
            version.Transaction = transaction;
            version.CommandText = $"PRAGMA user_version = {CurrentVersion};";
            version.ExecuteNonQuery();
        }

        transaction.Commit();
        return CurrentVersion;
    }

    /// <summary>读取当前 schema 版本。</summary>
    public static int ReadUserVersion(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version;";
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static void EnsureOwnershipColumns(SqliteConnection connection, SqliteTransaction transaction)
    {
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var info = connection.CreateCommand())
        {
            info.Transaction = transaction;
            info.CommandText = "PRAGMA table_info(packets);";
            using var reader = info.ExecuteReader();
            while (reader.Read())
            {
                existing.Add(reader.GetString(1));
            }
        }

        foreach (var (name, definition) in OwnershipColumns)
        {
            if (existing.Contains(name))
            {
                continue;
            }

            using var alter = connection.CreateCommand();
            alter.Transaction = transaction;
            alter.CommandText = $"ALTER TABLE packets ADD COLUMN {name} {definition};";
            alter.ExecuteNonQuery();
        }
    }
}

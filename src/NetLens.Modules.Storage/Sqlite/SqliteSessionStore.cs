namespace NetLens.Modules.Storage.Sqlite;

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Data.Sqlite;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// SQLite 会话库：WAL + 单连接串行化写入、append-only、同会话序号唯一（UNIQUE + 触发器）、游标分页查询。
/// </summary>
/// <remarks>ponytail: 单写者串行化（lock + 单连接）满足本地 CLI/单进程；跨进程共享读写由后续 Storage Host 承担。</remarks>
public sealed class SqliteSessionStore : ISessionStore, IDisposable
{
    private readonly SqliteConnectionFactory _factory;
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private readonly PacketBufferPool _pool;
    private readonly List<PacketBuffer> _rented = [];
    private readonly IClock _clock;
    private bool _disposed;

    /// <summary>打开（或创建）SQLite 会话库并执行迁移。</summary>
    public SqliteSessionStore(string databasePath, PacketBufferPool? pool = null, IClock? clock = null)
    {
        _factory = new SqliteConnectionFactory(databasePath);
        _connection = _factory.Open();
        try
        {
            _ = SqliteSchemaMigrator.Migrate(_connection);
        }
        catch
        {
            _connection.Dispose();
            throw;
        }

        _pool = pool ?? new PacketBufferPool();
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>数据库文件绝对路径。</summary>
    public string DatabasePath => _factory.DatabasePath;

    /// <inheritdoc />
    public ValueTask<long> CreateSessionAsync(string name, CaptureMode mode, CaptureSourceKind sourceKind, string? sourceFile, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO sessions (name, mode, source_kind, source_file, started_at_ns, state, packet_count, byte_count)
                VALUES ($name, $mode, $source, $file, $started, $state, 0, 0);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$name", name);
            command.Parameters.AddWithValue("$mode", (int)mode);
            command.Parameters.AddWithValue("$source", (int)sourceKind);
            command.Parameters.AddWithValue("$file", (object?)sourceFile ?? DBNull.Value);
            command.Parameters.AddWithValue("$started", SqliteValueConverters.ToNanos(_clock.UtcNow));
            command.Parameters.AddWithValue("$state", (int)SessionState.Open);
            var id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            return ValueTask.FromResult(id);
        }
    }

    /// <inheritdoc />
    public ValueTask CompleteSessionAsync(long sessionId, long packetCount, long byteCount, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                UPDATE sessions
                SET ended_at_ns = $ended, state = $state, packet_count = $count, byte_count = $bytes
                WHERE session_id = $id;
                """;
            command.Parameters.AddWithValue("$ended", SqliteValueConverters.ToNanos(_clock.UtcNow));
            command.Parameters.AddWithValue("$state", (int)SessionState.Closed);
            command.Parameters.AddWithValue("$count", packetCount);
            command.Parameters.AddWithValue("$bytes", byteCount);
            command.Parameters.AddWithValue("$id", sessionId);
            if (command.ExecuteNonQuery() == 0)
            {
                throw SessionNotFound(sessionId);
            }
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<SessionInfo?> GetSessionAsync(long sessionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = $"SELECT {SqlitePacketMapper.SessionColumns} FROM sessions WHERE session_id = $id;";
            command.Parameters.AddWithValue("$id", sessionId);
            using var reader = command.ExecuteReader();
            return ValueTask.FromResult(reader.Read() ? SqlitePacketMapper.ReadSession(reader) : null);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<SessionInfo>> ListSessionsAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            var list = new List<SessionInfo>();
            using var command = _connection.CreateCommand();
            command.CommandText = $"SELECT {SqlitePacketMapper.SessionColumns} FROM sessions ORDER BY session_id;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                list.Add(SqlitePacketMapper.ReadSession(reader));
            }

            return ValueTask.FromResult<IReadOnlyList<SessionInfo>>(list);
        }
    }

    /// <inheritdoc />
    public ValueTask AppendPacketsAsync(long sessionId, IReadOnlyList<PacketRecord> packets, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(packets);
        ct.ThrowIfCancellationRequested();
        if (packets.Count == 0)
        {
            return ValueTask.CompletedTask;
        }

        lock (_gate)
        {
            ThrowIfDisposed();
            using var transaction = _connection.BeginTransaction();
            EnsureSessionOpen(sessionId, transaction);
            var lastSequence = ReadLastSequence(sessionId, transaction);
            long addedBytes = 0;
            foreach (var packet in packets)
            {
                if (packet.Sequence <= lastSequence)
                {
                    throw new NetLensException(new ErrorInfo(
                        ErrorKind.Validation,
                        "storage.sequence.invalid",
                        $"包序号必须严格递增：收到 {packet.Sequence}，上一条为 {lastSequence}。"));
                }

                lastSequence = packet.Sequence;
                SqlitePacketWriter.Insert(_connection, transaction, sessionId, packet);
                addedBytes += packet.CapturedLength;
            }

            using (var update = _connection.CreateCommand())
            {
                update.Transaction = transaction;
                update.CommandText = """
                    UPDATE sessions
                    SET packet_count = packet_count + $count, byte_count = byte_count + $bytes
                    WHERE session_id = $id;
                    """;
                update.Parameters.AddWithValue("$count", packets.Count);
                update.Parameters.AddWithValue("$bytes", addedBytes);
                update.Parameters.AddWithValue("$id", sessionId);
                update.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        // 落盘实现已把字节写入库：成功追加后由存储释放包缓冲（失败路径由调用方释放）。
        foreach (var packet in packets)
        {
            packet.Buffer?.Release();
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask<PacketRecord?> GetPacketAsync(long packetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = $"SELECT {SqlitePacketMapper.PacketColumns} FROM packets WHERE packet_id = $id;";
            command.Parameters.AddWithValue("$id", packetId);
            using var reader = command.ExecuteReader();
            return ValueTask.FromResult(reader.Read() ? Materialize(reader) : null);
        }
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<PacketRecord> QueryPacketsAsync(PacketQuery query, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        List<PacketRecord> page;
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!SessionExists(query.SessionId))
            {
                throw SessionNotFound(query.SessionId);
            }

            page = ReadPage(query);
        }

        foreach (var packet in page)
        {
            ct.ThrowIfCancellationRequested();
            yield return packet;
        }

        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <inheritdoc />
    public ValueTask<int> CountPacketsAsync(long sessionId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!SessionExists(sessionId))
            {
                throw SessionNotFound(sessionId);
            }

            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM packets WHERE session_id = $id;";
            command.Parameters.AddWithValue("$id", sessionId);
            return ValueTask.FromResult(Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
    }

    /// <inheritdoc />
    public ValueTask FlushAsync(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = "PRAGMA wal_checkpoint(PASSIVE);";
            _ = command.ExecuteScalar();
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                using var command = _connection.CreateCommand();
                command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
                _ = command.ExecuteScalar();
            }
            catch (SqliteException)
            {
                // 关闭前 checkpoint 失败不影响释放。
            }

            _connection.Dispose();
            foreach (var buffer in _rented)
            {
                buffer.Release();
            }

            _rented.Clear();
        }
    }

    private List<PacketRecord> ReadPage(PacketQuery query)
    {
        var sql = new StringBuilder($"SELECT {SqlitePacketMapper.PacketColumns} FROM packets WHERE session_id = $session");
        if (query.AfterSequence is not null)
        {
            sql.Append(" AND sequence > $after");
        }

        if (query.AppProtocol is not null)
        {
            sql.Append(" AND app_protocol = $app");
        }

        if (query.Direction is not null)
        {
            sql.Append(" AND direction = $direction");
        }

        if (query.FlowId is not null)
        {
            sql.Append(" AND flow_id = $flow");
        }

        sql.Append(" ORDER BY sequence LIMIT $limit;");
        using var command = _connection.CreateCommand();
        command.CommandText = sql.ToString();
        command.Parameters.AddWithValue("$session", query.SessionId);
        command.Parameters.AddWithValue("$limit", query.EffectiveLimit);
        if (query.AfterSequence is { } after)
        {
            command.Parameters.AddWithValue("$after", after);
        }

        if (query.AppProtocol is { } app)
        {
            command.Parameters.AddWithValue("$app", (int)app);
        }

        if (query.Direction is { } direction)
        {
            command.Parameters.AddWithValue("$direction", (int)direction);
        }

        if (query.FlowId is { } flowId)
        {
            command.Parameters.AddWithValue("$flow", flowId);
        }

        var page = new List<PacketRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            page.Add(Materialize(reader));
        }

        return page;
    }

    private PacketRecord Materialize(SqliteDataReader reader)
    {
        var data = reader.GetFieldValue<byte[]>(SqlitePacketMapper.DataOrdinal);
        var meta = new RawPacket(
            ReadOnlyMemory<byte>.Empty,
            LinkType: reader.GetInt32(6),
            InterfaceId: reader.GetInt32(7),
            Timestamp: SqliteValueConverters.FromNanos(reader.GetInt64(3)),
            OriginalLength: reader.GetInt32(5),
            Direction: (PacketDirection)reader.GetInt32(9),
            SourceKind: (CaptureSourceKind)reader.GetInt32(8));
        var buffer = _pool.Rent(data, meta);
        _rented.Add(buffer);
        return SqlitePacketMapper.ReadPacket(reader, buffer);
    }

    private bool SessionExists(long sessionId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM sessions WHERE session_id = $id;";
        command.Parameters.AddWithValue("$id", sessionId);
        return command.ExecuteScalar() is not null;
    }

    private void EnsureSessionOpen(long sessionId, SqliteTransaction transaction)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT state FROM sessions WHERE session_id = $id;";
        command.Parameters.AddWithValue("$id", sessionId);
        var value = command.ExecuteScalar();
        if (value is null)
        {
            throw SessionNotFound(sessionId);
        }

        if (Convert.ToInt32(value, CultureInfo.InvariantCulture) != (int)SessionState.Open)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "storage.session.readonly", "会话已关闭，禁止追加包。"));
        }
    }

    private long ReadLastSequence(long sessionId, SqliteTransaction transaction)
    {
        using var command = _connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT COALESCE(MAX(sequence), 0) FROM packets WHERE session_id = $id;";
        command.Parameters.AddWithValue("$id", sessionId);
        return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);

    private static NetLensException SessionNotFound(long sessionId) =>
        new(new ErrorInfo(ErrorKind.NotFound, "storage.session.not_found", $"会话不存在：{sessionId}。"));
}

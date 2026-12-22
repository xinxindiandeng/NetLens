namespace NetLens.Modules.Storage.Sqlite;

using System.Globalization;
using Microsoft.Data.Sqlite;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// SQLite 选区备注存储（§24.2（11）F243）：只写用户输入文本与字节锚点，按「包 + 来源」查询。
/// </summary>
/// <remarks>ponytail: 与会话库共用同一 SQLite 文件但各自单连接串行化；备注量小（单包 &lt; 200 条），不做批量与缓存。</remarks>
public sealed class SqlitePacketNoteStore : INoteStore, IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private readonly IClock _clock;
    private bool _disposed;

    /// <summary>打开（或创建）备注库并执行迁移。</summary>
    /// <param name="databasePath">数据库文件路径（与会话库相同）。</param>
    /// <param name="clock">时钟（写 <c>created_at_ns</c>）。</param>
    public SqlitePacketNoteStore(string databasePath, IClock? clock = null)
    {
        var factory = new SqliteConnectionFactory(databasePath);
        _connection = factory.Open();
        try
        {
            _ = SqliteSchemaMigrator.Migrate(_connection);
        }
        catch
        {
            _connection.Dispose();
            throw;
        }

        _clock = clock ?? SystemClock.Instance;
    }

    /// <inheritdoc />
    public ValueTask<long> AddAsync(NoteAnchor anchor, string text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO packet_notes (packet_id, source, byte_offset, byte_length, text, created_at_ns)
                VALUES ($packet, $source, $offset, $length, $text, $created);
                SELECT last_insert_rowid();
                """;
            command.Parameters.AddWithValue("$packet", anchor.PacketId);
            command.Parameters.AddWithValue("$source", (int)anchor.Source);
            command.Parameters.AddWithValue("$offset", anchor.Offset);
            command.Parameters.AddWithValue("$length", anchor.Length);
            command.Parameters.AddWithValue("$text", text);
            command.Parameters.AddWithValue("$created", SqliteValueConverters.ToNanos(_clock.UtcNow));
            return ValueTask.FromResult(Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture));
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<PacketNote>> ListAsync(long packetId, ByteViewSource source, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT note_id, byte_offset, byte_length, text
                FROM packet_notes
                WHERE packet_id = $packet AND source = $source
                ORDER BY note_id;
                """;
            command.Parameters.AddWithValue("$packet", packetId);
            command.Parameters.AddWithValue("$source", (int)source);
            using var reader = command.ExecuteReader();
            var notes = new List<PacketNote>();
            while (reader.Read())
            {
                var anchor = new NoteAnchor(packetId, source, new ByteRange(reader.GetInt32(1), reader.GetInt32(2)));
                notes.Add(new PacketNote(reader.GetInt64(0), anchor, reader.GetString(3)));
            }

            return ValueTask.FromResult<IReadOnlyList<PacketNote>>(notes);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> RemoveAsync(long noteId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM packet_notes WHERE note_id = $id;";
            command.Parameters.AddWithValue("$id", noteId);
            return ValueTask.FromResult(command.ExecuteNonQuery() > 0);
        }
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
            _connection.Dispose();
        }
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}

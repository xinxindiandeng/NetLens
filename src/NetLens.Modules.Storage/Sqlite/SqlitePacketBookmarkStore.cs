namespace NetLens.Modules.Storage.Sqlite;

using Microsoft.Data.Sqlite;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Primitives;

/// <summary>
/// SQLite 包书签存储（F59 书签能力）：<c>packet_bookmarks</c> 表按 <c>packet_id</c> 主键唯一记录，随包级联删除。
/// </summary>
/// <remarks>ponytail: 与会话库共用同一 SQLite 文件但各自单连接串行化；书签量小（单包一行），不做批量与缓存。</remarks>
public sealed class SqlitePacketBookmarkStore : IBookmarkStore, IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();
    private readonly IClock _clock;
    private bool _disposed;

    /// <summary>打开（或创建）会话库并执行迁移。</summary>
    /// <param name="databasePath">数据库文件路径（与会话库相同）。</param>
    /// <param name="clock">时钟（写 <c>created_at_ns</c>）。</param>
    public SqlitePacketBookmarkStore(string databasePath, IClock? clock = null)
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
    public ValueTask<bool> ToggleAsync(long packetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            if (!PacketExists(packetId))
            {
                throw new KeyNotFoundException($"包不存在：{packetId}。");
            }

            using var transaction = _connection.BeginTransaction();
            using (var remove = _connection.CreateCommand())
            {
                remove.Transaction = transaction;
                remove.CommandText = "DELETE FROM packet_bookmarks WHERE packet_id = $packet;";
                remove.Parameters.AddWithValue("$packet", packetId);
                if (remove.ExecuteNonQuery() > 0)
                {
                    transaction.Commit();
                    return ValueTask.FromResult(false);
                }
            }

            using (var insert = _connection.CreateCommand())
            {
                insert.Transaction = transaction;
                insert.CommandText = "INSERT INTO packet_bookmarks (packet_id, created_at_ns) VALUES ($packet, $created);";
                insert.Parameters.AddWithValue("$packet", packetId);
                insert.Parameters.AddWithValue("$created", SqliteValueConverters.ToNanos(_clock.UtcNow));
                insert.ExecuteNonQuery();
            }

            transaction.Commit();
            return ValueTask.FromResult(true);
        }
    }

    /// <inheritdoc />
    public ValueTask<bool> IsBookmarkedAsync(long packetId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM packet_bookmarks WHERE packet_id = $packet LIMIT 1;";
            command.Parameters.AddWithValue("$packet", packetId);
            return ValueTask.FromResult(command.ExecuteScalar() is not null);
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

    private bool PacketExists(long packetId)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM packets WHERE packet_id = $packet LIMIT 1;";
        command.Parameters.AddWithValue("$packet", packetId);
        return command.ExecuteScalar() is not null;
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}

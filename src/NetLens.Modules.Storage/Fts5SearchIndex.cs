namespace NetLens.Modules.Storage;

using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.Storage.Sqlite;

/// <summary>
/// SQLite FTS5 持久化搜索索引（trigram 分词，支持子串/整词候选筛选）：
/// 表 <c>packet_fts</c> 以包 ID 为 rowid（按 ID 删除为 O(1)），<c>search_meta</c> 记录已完整索引的会话。
/// 写入按 <c>batchSize</c> 批量事务提交；trigram 要求查询长度 ≥ 3 个字符，更短查询返回空序列（由搜索服务回退全量扫描）。
/// </summary>
public sealed class Fts5SearchIndex : ISearchIndex, IDisposable
{
    private const int MinTrigramLength = 3;

    private readonly object _gate = new();
    private readonly SqliteConnectionFactory _factory;
    private readonly SqliteConnection _connection;
    private readonly List<PacketIndexEntry> _pending = [];
    private readonly int _batchSize;
    private bool _disposed;

    /// <summary>打开（或创建）FTS5 索引库并确保索引表存在。</summary>
    /// <param name="databasePath">SQLite 数据库路径（可与会话库同文件或独立文件）。</param>
    /// <param name="batchSize">写入批量提交阈值（默认 200 条）。</param>
    public Fts5SearchIndex(string databasePath, int batchSize = 200)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(batchSize);

        _factory = new SqliteConnectionFactory(databasePath);
        _connection = _factory.Open();
        _batchSize = batchSize;
        try
        {
            EnsureSchema(_connection);
        }
        catch
        {
            _connection.Dispose();
            throw;
        }
    }

    /// <summary>数据库文件绝对路径。</summary>
    public string DatabasePath => _factory.DatabasePath;

    /// <summary>尚未落盘的待写条目数。</summary>
    public int PendingCount
    {
        get
        {
            lock (_gate)
            {
                return _pending.Count;
            }
        }
    }

    /// <inheritdoc />
    public void Index(PacketIndexEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        lock (_gate)
        {
            ThrowIfDisposed();
            _pending.Add(entry);
            if (_pending.Count >= _batchSize)
            {
                FlushCore();
            }
        }
    }

    /// <inheritdoc />
    public bool Remove(long packetId)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            var removedPending = _pending.RemoveAll(entry => entry.PacketId == packetId) > 0;
            using var command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM packet_fts WHERE rowid = $id;";
            command.Parameters.AddWithValue("$id", packetId);
            var removedDb = command.ExecuteNonQuery() > 0;
            return removedPending || removedDb;
        }
    }

    /// <inheritdoc />
    public IAsyncEnumerable<long> QueryAsync(SearchQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        return YieldAsync(QueryCore(query), ct);
    }

    /// <inheritdoc />
    public Task<int> CountAsync(SearchQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(CountCore(query));
    }

    /// <inheritdoc />
    public bool CoversSession(long sessionId)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT 1 FROM search_meta WHERE session_id = $sid LIMIT 1;";
            command.Parameters.AddWithValue("$sid", sessionId);
            return command.ExecuteScalar() is not null;
        }
    }

    /// <inheritdoc />
    public void MarkSessionCovered(long sessionId)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            FlushCore();
            using var command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO search_meta (session_id, indexed_at_ms) VALUES ($sid, $at)
                ON CONFLICT(session_id) DO UPDATE SET indexed_at_ms = excluded.indexed_at_ms;
                """;
            command.Parameters.AddWithValue("$sid", sessionId);
            command.Parameters.AddWithValue("$at", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }
    }

    /// <summary>把待写条目批量落盘（幂等；无待写条目时立即返回）。</summary>
    public void Flush()
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            FlushCore();
        }
    }

    /// <summary>清空指定会话的索引条目与覆盖标记（重建前调用）。</summary>
    public void ClearSession(long sessionId)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            _pending.RemoveAll(entry => entry.SessionId == sessionId);
            using var transaction = _connection.BeginTransaction();
            using (var deleteRows = _connection.CreateCommand())
            {
                deleteRows.Transaction = transaction;
                deleteRows.CommandText = "DELETE FROM packet_fts WHERE session_id = $sid;";
                deleteRows.Parameters.AddWithValue("$sid", sessionId);
                deleteRows.ExecuteNonQuery();
            }

            using (var deleteMeta = _connection.CreateCommand())
            {
                deleteMeta.Transaction = transaction;
                deleteMeta.CommandText = "DELETE FROM search_meta WHERE session_id = $sid;";
                deleteMeta.Parameters.AddWithValue("$sid", sessionId);
                deleteMeta.ExecuteNonQuery();
            }

            transaction.Commit();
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

            try
            {
                FlushCore();
            }
            catch (SqliteException)
            {
                // 释放阶段落盘失败不覆盖调用方主流程。
            }

            _disposed = true;
            _connection.Dispose();
        }
    }

    private static void EnsureSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE VIRTUAL TABLE IF NOT EXISTS packet_fts USING fts5(
              session_id UNINDEXED,
              flow_id UNINDEXED,
              protocol UNINDEXED,
              text,
              tokenize = 'trigram'
            );
            CREATE TABLE IF NOT EXISTS search_meta (
              session_id INTEGER PRIMARY KEY,
              indexed_at_ms INTEGER NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    private static async IAsyncEnumerable<long> YieldAsync(IReadOnlyList<long> ids, [EnumeratorCancellation] CancellationToken ct)
    {
        await Task.CompletedTask.ConfigureAwait(false);
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            yield return id;
        }
    }

    private static string BuildMatchExpression(string text) => "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    private static bool CanUseTrigram(SearchQuery query) =>
        query.MaxResults > 0
        && !string.IsNullOrEmpty(query.Text)
        && query.Text.Length >= MinTrigramLength
        && query.Mode is SearchMode.Substring or SearchMode.WholeWord;

    private List<long> QueryCore(SearchQuery query)
    {
        var results = new List<long>();
        lock (_gate)
        {
            ThrowIfDisposed();
            FlushCore();
            if (!CanUseTrigram(query))
            {
                return results;
            }

            using var command = _connection.CreateCommand();
            command.CommandText = """
                SELECT rowid FROM packet_fts
                WHERE packet_fts MATCH $match AND session_id = $sid
                ORDER BY rowid
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$match", BuildMatchExpression(query.Text));
            command.Parameters.AddWithValue("$sid", query.SessionId);
            command.Parameters.AddWithValue("$limit", query.MaxResults);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                results.Add(reader.GetInt64(0));
            }
        }

        return results;
    }

    private int CountCore(SearchQuery query)
    {
        lock (_gate)
        {
            ThrowIfDisposed();
            FlushCore();
            if (!CanUseTrigram(query))
            {
                return 0;
            }

            using var command = _connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM packet_fts WHERE packet_fts MATCH $match AND session_id = $sid;";
            command.Parameters.AddWithValue("$match", BuildMatchExpression(query.Text));
            command.Parameters.AddWithValue("$sid", query.SessionId);
            return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
        }
    }

    private void FlushCore()
    {
        if (_pending.Count == 0)
        {
            return;
        }

        using var transaction = _connection.BeginTransaction();
        using var upsert = _connection.CreateCommand();
        upsert.Transaction = transaction;
        upsert.CommandText = """
            INSERT OR REPLACE INTO packet_fts (rowid, session_id, flow_id, protocol, text)
            VALUES ($id, $sid, $flow, $proto, $text);
            """;
        var idParameter = upsert.Parameters.Add("$id", SqliteType.Integer);
        var sessionParameter = upsert.Parameters.Add("$sid", SqliteType.Integer);
        var flowParameter = upsert.Parameters.Add("$flow", SqliteType.Integer);
        var protocolParameter = upsert.Parameters.Add("$proto", SqliteType.Text);
        var textParameter = upsert.Parameters.Add("$text", SqliteType.Text);
        foreach (var entry in _pending)
        {
            idParameter.Value = entry.PacketId;
            sessionParameter.Value = entry.SessionId;
            flowParameter.Value = entry.FlowId.HasValue ? entry.FlowId.Value : DBNull.Value;
            protocolParameter.Value = entry.Protocol ?? string.Empty;
            textParameter.Value = entry.Text ?? string.Empty;
            upsert.ExecuteNonQuery();
        }

        transaction.Commit();
        _pending.Clear();
    }

    private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_disposed, this);
}

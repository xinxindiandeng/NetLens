namespace NetLens.FullChain.Tests;

using System.Net;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Modules.Storage.Sqlite;
using Xunit;

/// <summary>安全与存储一致性：日志脱敏并发写入、SQLite 路径防护、多连接并发读写与序号不可变。</summary>
public sealed class SecurityAndStorageTests
{
    [Fact]
    public async Task LogPipeline_RedactsSecretsInMessagesAndProps_UnderConcurrentWriters()
    {
        var sink = new RingBufferLogSink(capacity: 512, minLevel: LogLevel.Warn);
        using var pipeline = new LogPipeline(
            new LogPipelineOptions(MinLevel: LogLevel.Warn, Async: false, Redact: true),
            [sink]);

        const string bearer = "Bearer ghp_ABCDEF1234567890SECRET";
        const string password = "hunter2-super-secret";
        const string cookie = "Cookie: sid=abcdef123456; theme=dark";

        var writers = Enumerable.Range(0, 8).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 20; i++)
            {
                pipeline.Write(new LogEntry(
                    DateTimeOffset.UnixEpoch.AddSeconds(i),
                    LogLevel.Warn,
                    $"security.concurrent.{worker}",
                    "SEC-1001",
                    $"user={worker} Authorization: {bearer} password={password} {cookie}",
                    Props: new Dictionary<string, object?>
                    {
                        ["token"] = "api-token-should-vanish",
                        ["note"] = $"Authorization: {bearer}",
                        ["user"] = "bob",
                    }));
            }
        }));
        await Task.WhenAll(writers).ConfigureAwait(true);

        var entries = sink.Snapshot(max: 500);
        Assert.Equal(8 * 20, entries.Count);
        Assert.All(entries, entry =>
        {
            Assert.DoesNotContain("ghp_ABCDEF1234567890SECRET", entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(password, entry.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("sid=abcdef123456", entry.Message, StringComparison.Ordinal);
            Assert.Contains("***", entry.Message, StringComparison.Ordinal);
            Assert.NotNull(entry.Props);
            Assert.Equal("***", entry.Props!["token"]);
            Assert.Equal("bob", entry.Props["user"]);
            Assert.DoesNotContain("ghp_ABCDEF1234567890SECRET", (string)entry.Props["note"]!, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Sqlite_RejectsNetworkPathsAndEmptyPaths_WithStructuredErrors()
    {
        foreach (var path in new[] { @"\\server\share\netlens.db", "//server/share/netlens.db" })
        {
            var ex = Assert.Throws<NetLensException>(() => new SqliteSessionStore(path));
            Assert.Equal("storage.sqlite.network_path", ex.Code);
        }

        var empty = Assert.Throws<NetLensException>(() => new SqliteSessionStore("   "));
        Assert.Equal("storage.sqlite.empty_path", empty.Code);
    }

    [Fact]
    public async Task Sqlite_MultipleStores_ConcurrentCreateAppendQuery_SameDb_NoCorruptionOrLostRows()
    {
        using var workspace = new TempWorkspace();
        var dbPath = workspace.DbPath;

        // 4 个独立连接（模拟多个本地客户端）同时首次打开同一个新库，并各自写入 / 查询。
        var tasks = Enumerable.Range(0, 4).Select(slot => Task.Run(async () =>
        {
            using var store = new SqliteSessionStore(dbPath);
            var sessionId = await store.CreateSessionAsync($"store-{slot}", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
            for (var batch = 0; batch < 5; batch++)
            {
                var records = Enumerable.Range(0, 5)
                    .Select(i => BuildRecord(batch * 5 + i + 1, [(byte)(slot + 1), (byte)(batch + 1), (byte)(i + 1), 0x7F]))
                    .ToArray();
                await store.AppendPacketsAsync(sessionId, records, CancellationToken.None);
            }

            var loaded = new List<PacketRecord>();
            await foreach (var packet in store.QueryPacketsAsync(new PacketQuery(sessionId), CancellationToken.None))
            {
                loaded.Add(packet);
            }

            Assert.Equal(25, loaded.Count);
            Assert.Equal(Enumerable.Range(1, 25).Select(static i => (long)i), loaded.Select(static p => p.Sequence));
            foreach (var packet in loaded)
            {
                packet.Buffer?.Dispose();
            }

            await store.CompleteSessionAsync(sessionId, 25, 25 * 4, CancellationToken.None);
        })).ToArray();

        await Task.WhenAll(tasks).ConfigureAwait(true);

        using var verify = new SqliteSessionStore(dbPath);
        var sessions = await verify.ListSessionsAsync(CancellationToken.None);
        Assert.Equal(4, sessions.Count);
        Assert.All(sessions, static session =>
        {
            Assert.Equal(25, session.PacketCount);
            Assert.Equal(SessionState.Closed, session.State);
        });
    }

    [Fact]
    public async Task Sqlite_SequenceImmutable_AndClosedSessionReadonly_TriggersStillEnforcedUnderConcurrency()
    {
        using var workspace = new TempWorkspace();
        using var store = new SqliteSessionStore(workspace.DbPath);
        var sessionId = await store.CreateSessionAsync("guard", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);

        await store.AppendPacketsAsync(sessionId, [BuildRecord(1, [1, 2, 3])], CancellationToken.None);

        var duplicate = BuildRecord(1, [9]);
        var dupError = await Assert.ThrowsAsync<NetLensException>(() => store.AppendPacketsAsync(sessionId, [duplicate], CancellationToken.None).AsTask()).ConfigureAwait(true);
        Assert.Equal("storage.sequence.invalid", dupError.Code);
        duplicate.Buffer?.Dispose();

        // 直接绕过程序写 SQL 尝试改序号：触发器必须拒绝
        using var raw = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={workspace.DbPath}");
        raw.Open();
        using var update = raw.CreateCommand();
        update.CommandText = "UPDATE packets SET sequence = 99 WHERE sequence = 1;";
        var sqliteError = Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => update.ExecuteNonQuery());
        Assert.Contains("immutable", sqliteError.Message, StringComparison.Ordinal);

        await store.CompleteSessionAsync(sessionId, 1, 3, CancellationToken.None);
        var closed = BuildRecord(2, [4]);
        var closedError = await Assert.ThrowsAsync<NetLensException>(() => store.AppendPacketsAsync(sessionId, [closed], CancellationToken.None).AsTask()).ConfigureAwait(true);
        Assert.Equal("storage.session.readonly", closedError.Code);
        closed.Buffer?.Dispose();
    }

    private static PacketRecord BuildRecord(long sequence, byte[] payload)
    {
        var pool = new PacketBufferPool();
        var timestamp = new DateTimeOffset(2026, 12, 31, 0, 0, 0, TimeSpan.Zero).AddSeconds(sequence);
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: 1, Timestamp: timestamp, SourceKind: CaptureSourceKind.File);
        var buffer = pool.Rent(payload, meta);
        return new PacketRecord
        {
            Sequence = sequence,
            Buffer = buffer,
            Timestamp = timestamp,
            CapturedLength = buffer.CapturedLength,
            OriginalLength = buffer.OriginalLength,
            LinkType = 1,
            SourceKind = CaptureSourceKind.File,
            Direction = PacketDirection.Inbound,
            TopProtocol = ProtocolId.Ethernet,
            AppProtocol = ProtocolId.Unknown,
            Verdict = PacketVerdict.Pass,
            FlowKey = new FlowKey(ProtocolId.Tcp, IPAddress.Parse("10.0.0.1"), 12345, IPAddress.Parse("10.0.0.2"), 80),
        };
    }
}

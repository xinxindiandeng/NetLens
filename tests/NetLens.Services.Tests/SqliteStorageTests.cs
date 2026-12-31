namespace NetLens.Services.Tests;

using Microsoft.Data.Sqlite;
using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Storage;
using NetLens.Modules.Storage.Sqlite;
using Xunit;

public sealed class SqliteStorageTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public SqliteStorageTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 忽略清理失败（文件句柄由测试自身释放）。
        }
    }

    [Fact]
    public async Task Import_PersistsAcrossStoreReopen_AndSupportsQueryDetailExport()
    {
        var dbPath = Path.Combine(_workspace, "netlens.db");
        var pcapPath = Path.Combine(_workspace, "sample.pcap");
        var exportPath = Path.Combine(_workspace, "out.pcapng");
        var start = new DateTimeOffset(2026, 4, 5, 6, 7, 8, TimeSpan.Zero);
        File.WriteAllBytes(pcapPath, PcapFixture.BuildPcap(
        [
            (start, PcapFixture.HttpGetFrame()),
            (start.AddMilliseconds(20), PcapFixture.DnsQueryFrame()),
        ]));

        long sessionId;
        using (var first = new TestHost(databasePath: dbPath))
        {
            var imported = await first.ImportUseCase().ExecuteAsync(pcapPath, "sqlite-demo", CancellationToken.None);
            Assert.True(imported.IsSuccess);
            sessionId = imported.Value!.SessionId;
            Assert.Equal(2, imported.Value.PacketCount);
        }

        using (var second = new TestHost(databasePath: dbPath))
        {
            var sessions = await second.ListUseCase().ExecuteAsync(CancellationToken.None);
            Assert.True(sessions.IsSuccess);
            var session = Assert.Single(sessions.Value!);
            Assert.Equal(sessionId, session.Id);
            Assert.Equal("sqlite-demo", session.Name);
            Assert.Equal(SessionState.Closed, session.State);
            Assert.Equal(2, session.PacketCount);

            var page = await second.QueryUseCase().ExecuteAsync(sessionId, null, 10, CancellationToken.None);
            Assert.True(page.IsSuccess);
            Assert.Equal(new long[] { 1, 2 }, page.Value!.Items.Select(row => row.Sequence).ToArray());
            Assert.Equal(ProtocolId.Http1, page.Value.Items[0].AppProtocol);
            Assert.Equal(ProtocolId.Dns, page.Value.Items[1].AppProtocol);

            var detail = await second.DetailUseCase().ExecuteAsync(1, CancellationToken.None);
            Assert.True(detail.IsSuccess);
            Assert.NotNull(detail.Value!.Root);
            Assert.Equal("eth", detail.Value.Root!.FilterName);

            var exported = await second.ExportUseCase().ExecuteAsync(sessionId, exportPath, CancellationToken.None);
            Assert.True(exported.IsSuccess);
            Assert.True(exported.Value!.ByteCount > 0);
        }

        using (var third = new TestHost(databasePath: dbPath))
        {
            var reimported = await third.ImportUseCase().ExecuteAsync(exportPath, "reimported", CancellationToken.None);
            Assert.True(reimported.IsSuccess);
            Assert.Equal(2, reimported.Value!.PacketCount);
        }
    }

    [Fact]
    public async Task Append_NonIncreasingSequence_Throws_AndKeepsPreviousBatch()
    {
        var dbPath = Path.Combine(_workspace, "seq.db");
        using var store = new SqliteSessionStore(dbPath);
        var sessionId = await store.CreateSessionAsync("seq", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
        var first = BuildRecord(1, [1, 2, 3]);
        await store.AppendPacketsAsync(sessionId, [first], CancellationToken.None);

        var duplicate = BuildRecord(1, [4, 5]);
        var ex = await Assert.ThrowsAsync<NetLensException>(() =>
            store.AppendPacketsAsync(sessionId, [duplicate], CancellationToken.None).AsTask());
        Assert.Equal("storage.sequence.invalid", ex.Code);
        Assert.Equal(1, await store.CountPacketsAsync(sessionId, CancellationToken.None));
        duplicate.Buffer!.Release();
    }

    [Fact]
    public async Task ClosedSession_RejectsAppend_WithReadonlyError()
    {
        var dbPath = Path.Combine(_workspace, "readonly.db");
        using var store = new SqliteSessionStore(dbPath);
        var sessionId = await store.CreateSessionAsync("closed", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
        await store.CompleteSessionAsync(sessionId, 0, 0, CancellationToken.None);

        var ex = await Assert.ThrowsAsync<NetLensException>(() =>
            store.AppendPacketsAsync(sessionId, [BuildRecord(1, [1])], CancellationToken.None).AsTask());
        Assert.Equal("storage.session.readonly", ex.Code);
    }

    [Fact]
    public async Task UpdateSequence_IsRejectedByTrigger()
    {
        var dbPath = Path.Combine(_workspace, "trigger.db");
        using (var store = new SqliteSessionStore(dbPath))
        {
            var sessionId = await store.CreateSessionAsync("trigger", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
            var record = BuildRecord(1, [1, 2]);
            await store.AppendPacketsAsync(sessionId, [record], CancellationToken.None);
        }

        using var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE packets SET sequence = 99 WHERE sequence = 1;";
        var ex = Assert.Throws<SqliteException>(() => command.ExecuteNonQuery());
        Assert.Contains("immutable", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void NetworkPath_IsRejected()
    {
        var ex = Assert.Throws<NetLensException>(() => new SqliteSessionStore(@"\\server\share\netlens.db"));
        Assert.Equal("storage.sqlite.network_path", ex.Code);
    }

    [Fact]
    public async Task Query_FiltersByProtocolAndCursor()
    {
        var dbPath = Path.Combine(_workspace, "filter.db");
        using var store = new SqliteSessionStore(dbPath);
        var sessionId = await store.CreateSessionAsync("filter", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
        var records = new[]
        {
            BuildRecord(1, [1], ProtocolId.Http1, PacketDirection.Inbound),
            BuildRecord(2, [2], ProtocolId.Dns, PacketDirection.Outbound),
            BuildRecord(3, [3], ProtocolId.Http1, PacketDirection.Outbound),
        };
        await store.AppendPacketsAsync(sessionId, records, CancellationToken.None);

        var filtered = new List<PacketRecord>();
        await foreach (var packet in store.QueryPacketsAsync(new PacketQuery(sessionId, AppProtocol: ProtocolId.Http1), CancellationToken.None))
        {
            filtered.Add(packet);
        }

        Assert.Equal(new long[] { 1, 3 }, filtered.Select(p => p.Sequence).ToArray());

        var page = new List<PacketRecord>();
        await foreach (var packet in store.QueryPacketsAsync(new PacketQuery(sessionId, AfterSequence: 1, Limit: 1), CancellationToken.None))
        {
            page.Add(packet);
        }

        Assert.Equal(2, Assert.Single(page).Sequence);
    }

    [Fact]
    public async Task Export_WritesInterfaceLinkTypeFromFirstPacket()
    {
        // 回环抓包的帧链路类型是 DLT_NULL(0)，导出 pcapng 的 IDB 必须跟着走，否则 tshark/Wireshark 解析成 data 而非 IP。
        var dbPath = Path.Combine(_workspace, "linktype.db");
        using var store = new SqliteSessionStore(dbPath);
        var sessionId = await store.CreateSessionAsync("loopback", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
        await store.AppendPacketsAsync(sessionId, [BuildRecord(1, [1, 2, 3], linkType: 0)], CancellationToken.None);

        using var stream = new MemoryStream();
        await new PcapngWriter(store).ExportAsync(new ExportRequest(sessionId, ExportFormat.PcapNg), stream, CancellationToken.None);

        // 布局：SHB 28 字节后紧跟 IDB，IDB 的 LinkType 位于 36..38。
        var bytes = stream.ToArray();
        Assert.Equal(0x0A0D0D0Au, BitConverter.ToUInt32(bytes, 0));
        Assert.Equal(1u, BitConverter.ToUInt32(bytes, 28));
        Assert.Equal(0, BitConverter.ToUInt16(bytes, 36));
    }

    [Fact]
    public async Task Export_MultiLinkTypeSession_WritesOneInterfaceBlockPerLinkType()
    {
        // 多网卡混合会话：以太网 + 回环帧的链路类型不同，必须各写一个 IDB，且 EPB 的 interface_id 指到对应接口。
        var dbPath = Path.Combine(_workspace, "multi-linktype.db");
        using var store = new SqliteSessionStore(dbPath);
        var sessionId = await store.CreateSessionAsync("multi", CaptureMode.Interface, CaptureSourceKind.Pcap, null, CancellationToken.None);
        await store.AppendPacketsAsync(
            sessionId,
            [BuildRecord(1, [1, 2, 3], linkType: 1), BuildRecord(2, [4, 5, 6], linkType: 0)],
            CancellationToken.None);

        using var stream = new MemoryStream();
        await new PcapngWriter(store).ExportAsync(new ExportRequest(sessionId, ExportFormat.PcapNg), stream, CancellationToken.None);

        var bytes = stream.ToArray();
        var linkTypes = new List<int>();
        var packetInterfaces = new List<ushort>();
        var offset = 0;
        while (offset + 8 <= bytes.Length)
        {
            var type = BitConverter.ToUInt32(bytes, offset);
            var length = (int)BitConverter.ToUInt32(bytes, offset + 4);
            Assert.True(length >= 12 && offset + length <= bytes.Length, $"区块长度非法：offset={offset} length={length}");
            if (type == 1)
            {
                linkTypes.Add(BitConverter.ToUInt16(bytes, offset + 8));
            }
            else if (type == 6)
            {
                packetInterfaces.Add(BitConverter.ToUInt16(bytes, offset + 8));
            }

            offset += length;
        }

        Assert.Equal(bytes.Length, offset);
        Assert.Equal([1, 0], linkTypes);
        Assert.Equal<ushort[]>([0, 1], [.. packetInterfaces]);
    }

    [Fact]
    public async Task PacketNotes_AreScopedBySource_AndPersistAcrossReopen()
    {
        // §24.2（11）：备注只按「包 + 来源」归属，换个来源不串；重开连接后仍在（持久化）。
        var dbPath = Path.Combine(_workspace, "notes.db");
        long packetId = 0;
        using (var store = new SqliteSessionStore(dbPath))
        {
            var sessionId = await store.CreateSessionAsync("notes", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
            await store.AppendPacketsAsync(sessionId, [BuildRecord(1, [1, 2, 3])], CancellationToken.None);
            await foreach (var packet in store.QueryPacketsAsync(new PacketQuery(sessionId), CancellationToken.None))
            {
                packetId = packet.Id;
                break;
            }
        }

        using (var store = new SqlitePacketNoteStore(dbPath))
        {
            var notes = new ManagePacketNotesUseCase(store, new UseCaseRunner());
            var added = await notes.AddAsync(
                new NoteAnchor(packetId, ByteViewSource.RawFrame, new ByteRange(1, 2)),
                "  起始两字节  ",
                CancellationToken.None);
            Assert.True(added.IsSuccess);
            Assert.Equal("起始两字节", added.Value!.Text);
            Assert.Equal(1, added.Value.Anchor.Offset);

            var blank = await notes.AddAsync(new NoteAnchor(packetId, ByteViewSource.RawFrame, new ByteRange(1, 2)), "   ", CancellationToken.None);
            Assert.False(blank.IsSuccess);
            Assert.Equal("app.note.empty_text", blank.Error!.Code);

            var raw = await notes.ListAsync(packetId, ByteViewSource.RawFrame, CancellationToken.None);
            Assert.True(raw.IsSuccess);
            Assert.Single(raw.Value!);

            var payload = await notes.ListAsync(packetId, ByteViewSource.TransportPayload, CancellationToken.None);
            Assert.True(payload.IsSuccess);
            Assert.Empty(payload.Value!);
        }

        using (var reopened = new SqlitePacketNoteStore(dbPath))
        {
            var listed = await new ManagePacketNotesUseCase(reopened, new UseCaseRunner())
                .ListAsync(packetId, ByteViewSource.RawFrame, CancellationToken.None);
            Assert.True(listed.IsSuccess);
            Assert.Single(listed.Value!);
        }
    }

    [Fact]
    public async Task PacketNote_Remove_DeletesAndPublishesChange()
    {
        // §24.2（11）：删除后列表清空，并发出 NoteChanged（包 + 来源）供界面增量刷新；重复删除返回 NotFound
        var dbPath = Path.Combine(_workspace, "notes-remove.db");
        long packetId = 0;
        using (var sessions = new SqliteSessionStore(dbPath))
        {
            var sessionId = await sessions.CreateSessionAsync("note-remove", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
            await sessions.AppendPacketsAsync(sessionId, [BuildRecord(1, [1, 2, 3])], CancellationToken.None);
            await foreach (var packet in sessions.QueryPacketsAsync(new PacketQuery(sessionId), CancellationToken.None))
            {
                packetId = packet.Id;
                break;
            }
        }

        using var store = new SqlitePacketNoteStore(dbPath);
        var bus = new TypedAppEventBus();
        var changes = new List<NoteChanged>();
        bus.Subscribe<NoteChanged>((change, _) =>
        {
            changes.Add(change);
            return ValueTask.CompletedTask;
        });

        var notes = new ManagePacketNotesUseCase(store, new UseCaseRunner(), events: bus);
        var added = await notes.AddAsync(new NoteAnchor(packetId, ByteViewSource.RawFrame, new ByteRange(0, 2)), "x", CancellationToken.None);
        Assert.True(added.IsSuccess);
        Assert.Equal(new NoteChanged(0, added.Value!.Id, packetId, Deleted: false, ByteViewSource.RawFrame), Assert.Single(changes));

        var removed = await notes.RemoveAsync(added.Value!, CancellationToken.None);
        Assert.True(removed.IsSuccess);
        Assert.Equal(2, changes.Count);
        Assert.Equal(new NoteChanged(0, added.Value!.Id, packetId, Deleted: true, ByteViewSource.RawFrame), changes[1]);
        Assert.Empty((await notes.ListAsync(packetId, ByteViewSource.RawFrame, CancellationToken.None)).Value!);

        var again = await notes.RemoveAsync(added.Value!, CancellationToken.None);
        Assert.False(again.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, again.Error!.Kind);
    }

    [Fact]
    public async Task Ownership_IsPersistedAndReadBack_WithNullForUnattributedPackets()
    {
        var dbPath = Path.Combine(_workspace, "ownership.db");
        var owner = new PacketOwnership(
            "win:path:0123456789abcdef",
            "chrome.exe",
            100,
            @"C:\Program Files\Google\Chrome\Application\chrome.exe",
            AppAttributionSource.WindowsTcpTable,
            AttributionConfidence.High);
        using (var store = new SqliteSessionStore(dbPath))
        {
            var sessionId = await store.CreateSessionAsync("ownership", CaptureMode.Application, CaptureSourceKind.Pcap, null, CancellationToken.None);
            await store.AppendPacketsAsync(
                sessionId,
                [
                    BuildRecord(1, [1, 2, 3]) with { Ownership = owner },
                    BuildRecord(2, [4, 5]) with { Ownership = null },
                ],
                CancellationToken.None);
        }

        using var reopened = new SqliteSessionStore(dbPath);
        var packets = new List<PacketRecord>();
        await foreach (var packet in reopened.QueryPacketsAsync(new PacketQuery(1), CancellationToken.None))
        {
            packets.Add(packet);
        }

        Assert.Equal(2, packets.Count);
        Assert.Equal(owner, packets[0].Ownership);
        Assert.Null(packets[1].Ownership);

        // 直接核对落库列，确保不是仅靠同进程缓存。
        using var connection = new SqliteConnection($"Data Source={dbPath}");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT owner_app_id, owner_process, owner_pid, owner_path, owner_source, owner_confidence FROM packets ORDER BY sequence;";
        using var reader = command.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(owner.AppId, reader.GetString(0));
        Assert.Equal(owner.ProcessName, reader.GetString(1));
        Assert.Equal(owner.Pid, reader.GetInt32(2));
        Assert.Equal(owner.Path, reader.GetString(3));
        Assert.Equal((int)owner.Source, reader.GetInt32(4));
        Assert.Equal((int)owner.Confidence, reader.GetInt32(5));
        Assert.True(reader.Read());
        Assert.True(reader.IsDBNull(0));
        Assert.True(reader.IsDBNull(5));
    }

    [Fact]
    public async Task Migration_AddsOwnershipColumnsToVersion2Database()
    {
        var dbPath = Path.Combine(_workspace, "legacy-v2.db");
        using (var connection = new SqliteConnection($"Data Source={dbPath}"))
        {
            connection.Open();
            using var create = connection.CreateCommand();
            create.CommandText = """
                CREATE TABLE packets (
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
                  UNIQUE(session_id, sequence)
                );
                PRAGMA user_version = 2;
                """;
            create.ExecuteNonQuery();
        }

        using (var migrate = new SqliteSessionStore(dbPath))
        {
            // 打开即触发 v2 → v3 增量迁移（CREATE TABLE IF NOT EXISTS 不补列，需 ALTER 补齐）。
            Assert.NotNull(migrate);
        }

        using (var check = new SqliteConnection($"Data Source={dbPath}"))
        {
            check.Open();
            var columns = new List<string>();
            using (var info = check.CreateCommand())
            {
                info.CommandText = "PRAGMA table_info(packets);";
                using var reader = info.ExecuteReader();
                while (reader.Read())
                {
                    columns.Add(reader.GetString(1));
                }
            }

            Assert.Contains("owner_app_id", columns);
            Assert.Contains("owner_process", columns);
            Assert.Contains("owner_pid", columns);
            Assert.Contains("owner_path", columns);
            Assert.Contains("owner_source", columns);
            Assert.Contains("owner_confidence", columns);
            Assert.Equal(SqliteSchemaMigrator.CurrentVersion, SqliteSchemaMigrator.ReadUserVersion(check));
        }

        // 旧库迁移后可直接写入带归属的包并读回。
        var owner = new PacketOwnership(
            "win:name:chrome",
            "chrome.exe",
            100,
            null,
            AppAttributionSource.WindowsUdpTable,
            AttributionConfidence.Exact);
        using (var store = new SqliteSessionStore(dbPath))
        {
            var sessionId = await store.CreateSessionAsync("legacy", CaptureMode.Application, CaptureSourceKind.Pcap, null, CancellationToken.None);
            await store.AppendPacketsAsync(sessionId, [BuildRecord(1, [9, 8]) with { Ownership = owner }], CancellationToken.None);
            var first = Assert.Single(await CollectAsync(store, sessionId));
            Assert.Equal(owner, first.Ownership);
        }
    }

    private static async Task<List<PacketRecord>> CollectAsync(SqliteSessionStore store, long sessionId)
    {
        var packets = new List<PacketRecord>();
        await foreach (var packet in store.QueryPacketsAsync(new PacketQuery(sessionId), CancellationToken.None))
        {
            packets.Add(packet);
        }

        return packets;
    }

    private static PacketRecord BuildRecord(long sequence, byte[] payload, ProtocolId app = ProtocolId.Unknown, PacketDirection direction = PacketDirection.Inbound, int linkType = 1)
    {
        var pool = new PacketBufferPool();
        var timestamp = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddSeconds(sequence);
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: linkType, Timestamp: timestamp, SourceKind: CaptureSourceKind.File, Direction: direction);
        var buffer = pool.Rent(payload, meta);
        return new PacketRecord
        {
            Sequence = sequence,
            Buffer = buffer,
            Timestamp = timestamp,
            CapturedLength = buffer.CapturedLength,
            OriginalLength = buffer.OriginalLength,
            LinkType = linkType,
            SourceKind = CaptureSourceKind.File,
            Direction = direction,
            TopProtocol = ProtocolId.Ethernet,
            AppProtocol = app,
            Verdict = PacketVerdict.Pass,
            FlowKey = new FlowKey(ProtocolId.Tcp, System.Net.IPAddress.Parse("10.0.0.1"), 12345, System.Net.IPAddress.Parse("10.0.0.2"), 80),
        };
    }

    [Fact]
    public async Task PacketBookmarks_TogglePersists_RejectsMissingPacket_AndCascadesWithPacket()
    {
        var dbPath = Path.Combine(_workspace, "bookmarks.db");
        long packetId = 0;
        long sessionId;
        using (var sessions = new SqliteSessionStore(dbPath))
        {
            sessionId = await sessions.CreateSessionAsync("bookmarks", CaptureMode.FileImport, CaptureSourceKind.File, null, CancellationToken.None);
            await sessions.AppendPacketsAsync(sessionId, [BuildRecord(1, [1, 2, 3])], CancellationToken.None);
            await foreach (var packet in sessions.QueryPacketsAsync(new PacketQuery(sessionId), CancellationToken.None))
            {
                packetId = packet.Id;
                break;
            }
        }

        using (var bookmarks = new SqlitePacketBookmarkStore(dbPath))
        {
            Assert.False(await bookmarks.IsBookmarkedAsync(packetId, CancellationToken.None));
            Assert.True(await bookmarks.ToggleAsync(packetId, CancellationToken.None));
            Assert.True(await bookmarks.IsBookmarkedAsync(packetId, CancellationToken.None));
            await Assert.ThrowsAsync<KeyNotFoundException>(async () => await bookmarks.ToggleAsync(999_999, CancellationToken.None));
        }

        using (var reopened = new SqlitePacketBookmarkStore(dbPath))
        {
            Assert.True(await reopened.IsBookmarkedAsync(packetId, CancellationToken.None));
            Assert.False(await reopened.ToggleAsync(packetId, CancellationToken.None));
            Assert.False(await reopened.IsBookmarkedAsync(packetId, CancellationToken.None));
            Assert.True(await reopened.ToggleAsync(packetId, CancellationToken.None));
        }

        // schema 版本提升到 v4，书签表存在；删除会话包后书签随外键级联删除
        using (var check = new SqliteConnection($"Data Source={dbPath}"))
        {
            check.Open();
            Assert.Equal(4, SqliteSchemaMigrator.ReadUserVersion(check));
            Assert.Equal(SqliteSchemaMigrator.CurrentVersion, SqliteSchemaMigrator.ReadUserVersion(check));
            using var cleanup = check.CreateCommand();
            cleanup.CommandText = "PRAGMA foreign_keys=ON; DELETE FROM sessions WHERE session_id = $session;";
            cleanup.Parameters.AddWithValue("$session", sessionId);
            cleanup.ExecuteNonQuery();
        }

        using (var afterCascade = new SqlitePacketBookmarkStore(dbPath))
        {
            Assert.False(await afterCascade.IsBookmarkedAsync(packetId, CancellationToken.None));
        }
    }

}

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
}

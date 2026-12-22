namespace NetLens.Services.Tests;

using NetLens.Kernel.Binary;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Binary;
using NetLens.Services.Notes;
using NetLens.Services.Query;
using Xunit;

/// <summary><see cref="PacketBinaryViewService"/> 服务行为：窗口分页、来源可用性、选区格式化/复制与模式查找。</summary>
public sealed class PacketBinaryViewServiceTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));

    public PacketBinaryViewServiceTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    [Fact]
    public async Task RawFrameWindow_ReturnsBytesAndProtocolRegions()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var record = await ImportFirstPacketAsync(host, ct);
        var service = new PacketBinaryViewService(host.Inspection);

        var window = await service.GetWindowAsync(record.Id, ByteViewSource.RawFrame, 0, 4096, ct);

        Assert.True(window.IsSuccess);
        Assert.False(window.Value!.Unavailable);
        Assert.False(window.Value.Truncated);
        Assert.Equal(14 + 20 + 20 + HttpPayload.Length, window.Value.Bytes.Length);
        Assert.Equal(window.Value.TotalBytes, window.Value.Bytes.Length);
        Assert.Contains(window.Value.Regions, static region => region.Kind == ByteRegionKind.Link);
        Assert.Contains(window.Value.Regions, static region => region.Kind == ByteRegionKind.Network);
        Assert.Contains(window.Value.Regions, static region => region.Kind == ByteRegionKind.Transport);
        Assert.Contains(window.Value.Regions, static region => region.Kind == ByteRegionKind.App);
    }

    [Fact]
    public async Task Window_ClampsOffsetAndReportsTruncation()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var record = await ImportFirstPacketAsync(host, ct);
        var service = new PacketBinaryViewService(host.Inspection);

        var partial = await service.GetWindowAsync(record.Id, ByteViewSource.RawFrame, 10, 8, ct);
        Assert.True(partial.IsSuccess);
        Assert.True(partial.Value!.Truncated);
        Assert.Equal(10, partial.Value.Offset);
        Assert.Equal(8, partial.Value.Bytes.Length);

        var beyond = await service.GetWindowAsync(record.Id, ByteViewSource.RawFrame, 999999, 8, ct);
        Assert.True(beyond.IsSuccess);
        Assert.Empty(beyond.Value!.Bytes);
        Assert.False(beyond.Value.Truncated);
    }

    [Fact]
    public async Task TransportPayload_ReturnsApplicationBytes_UnavailableSourcesReturnReason()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var record = await ImportFirstPacketAsync(host, ct);
        var service = new PacketBinaryViewService(host.Inspection);

        var payload = await service.GetWindowAsync(record.Id, ByteViewSource.TransportPayload, 0, 4096, ct);
        Assert.True(payload.IsSuccess);
        Assert.False(payload.Value!.Unavailable);
        Assert.Equal(HttpPayload, System.Text.Encoding.ASCII.GetString(payload.Value.Bytes));
        Assert.Contains("载荷起点", payload.Value.SourceNote, StringComparison.Ordinal);

        var stream = await service.GetWindowAsync(record.Id, ByteViewSource.ReassembledStream, 0, 64, ct);
        Assert.True(stream.IsSuccess);
        Assert.True(stream.Value!.Unavailable);
        Assert.Empty(stream.Value.Bytes);
        Assert.False(string.IsNullOrWhiteSpace(stream.Value.SourceNote));

        var sources = await service.GetSourcesAsync(record.Id, ct);
        Assert.True(sources.IsSuccess);
        Assert.Equal(Enum.GetValues<ByteViewSource>().Length, sources.Value!.Count);
        Assert.True(sources.Value.Single(item => item.Source == ByteViewSource.RawFrame).Available);
        Assert.True(sources.Value.Single(item => item.Source == ByteViewSource.TransportPayload).Available);
        Assert.False(sources.Value.Single(item => item.Source == ByteViewSource.ModifiedPreview).Available);
    }

    [Fact]
    public async Task FormatSelectionAndCopy_ProduceHexOrTextWithProgress()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var record = await ImportFirstPacketAsync(host, ct);
        var service = new PacketBinaryViewService(host.Inspection);
        var selection = new ByteRange(54, 3);

        var hex = await service.FormatSelectionAsync(record.Id, ByteViewSource.RawFrame, selection, ByteSelectionFormat.Hex, ByteTextEncoding.Ascii, ct);
        Assert.True(hex.IsSuccess);
        Assert.Equal("47 45 54", hex.Value!.Text);
        Assert.Equal(3, hex.Value.Length);

        var text = await service.FormatSelectionAsync(record.Id, ByteViewSource.RawFrame, selection, ByteSelectionFormat.Text, ByteTextEncoding.Ascii, ct);
        Assert.True(text.IsSuccess);
        Assert.Equal("GET", text.Value!.Text);

        using var output = new MemoryStream();
        var progress = new List<long>();
        var copied = await service.CopySelectionToAsync(
            record.Id,
            ByteViewSource.RawFrame,
            selection,
            ByteSelectionFormat.Hex,
            ByteTextEncoding.Ascii,
            output,
            new SynchronousProgress(progress),
            ct);
        Assert.True(copied.IsSuccess);
        Assert.Equal(8, copied.Value);
        Assert.Equal("47 45 54", System.Text.Encoding.ASCII.GetString(output.ToArray()));
        Assert.Equal([8L], progress);

        var invalid = await service.FormatSelectionAsync(record.Id, ByteViewSource.RawFrame, new ByteRange(54, 99999), ByteSelectionFormat.Hex, ByteTextEncoding.Ascii, ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("binary.selection.invalid", invalid.Error!.Code);
    }

    [Fact]
    public async Task Find_FindsTextAndHexPatternsWithinWindow()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var record = await ImportFirstPacketAsync(host, ct);
        var service = new PacketBinaryViewService(host.Inspection);

        var found = await service.FindAsync(record.Id, ByteViewSource.RawFrame, "index.html", hexPattern: false, 0, 4096, 10, ct);
        Assert.True(found.IsSuccess);
        var hit = Assert.Single(found.Value!.Hits);
        Assert.Equal(54 + 5, hit.Offset);
        Assert.Equal(10, hit.Length);
        Assert.False(found.Value.MoreAvailable);

        var hexHits = await service.FindAsync(record.Id, ByteViewSource.RawFrame, "47 45 54", hexPattern: true, 0, 4096, 10, ct);
        Assert.True(hexHits.IsSuccess);
        Assert.Contains(hexHits.Value!.Hits, static item => item.Offset == 54 && item.Length == 3);

        var limited = await service.FindAsync(record.Id, ByteViewSource.RawFrame, "65", hexPattern: true, 0, 4096, 1, ct);
        Assert.True(limited.IsSuccess);
        Assert.Single(limited.Value!.Hits);
        Assert.True(limited.Value.MoreAvailable);

        var badPattern = await service.FindAsync(record.Id, ByteViewSource.RawFrame, "zz", hexPattern: true, 0, 4096, 10, ct);
        Assert.False(badPattern.IsSuccess);
        Assert.Equal("binary.find.invalid_pattern", badPattern.Error!.Code);

        var unavailable = await service.FindAsync(record.Id, ByteViewSource.ReassembledStream, "GET", hexPattern: false, 0, 4096, 10, ct);
        Assert.False(unavailable.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, unavailable.Error!.Kind);
    }

    [Fact]
    public async Task InvalidPacketId_ReturnsStructuredValidationError()
    {
        using var host = new TestHost();
        var ct = TestContext.Current.CancellationToken;
        var service = new PacketBinaryViewService(host.Inspection);

        var result = await service.GetWindowAsync(0, ByteViewSource.RawFrame, 0, 16, ct);
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("app.packet.invalid_id", result.Error.Code);
    }

    private const string HttpPayload = "GET /index.html HTTP/1.1\r\nHost: example.com\r\nUser-Agent: netlens-test\r\n\r\n";

    private async Task<PacketRecord> ImportFirstPacketAsync(TestHost host, CancellationToken ct)
    {
        var path = Path.Combine(_workspace, "http.pcap");
        File.WriteAllBytes(path, PcapFixture.BuildPcap([(new DateTimeOffset(2026, 6, 10, 9, 0, 0, TimeSpan.Zero), PcapFixture.HttpGetFrame())]));
        var handle = await host.Sessions.ImportAsync(path, "binary-view", ct);
        await foreach (var record in host.Query.QueryPacketsAsync(new PacketQuery(handle.SessionId), ct))
        {
            return record;
        }

        throw new InvalidOperationException("导入的 pcap 没有包。");
    }

    private sealed class SynchronousProgress(List<long> values) : IProgress<long>
    {
        public void Report(long value) => values.Add(value);
    }
}

/// <summary><see cref="PacketNoteService"/> 服务行为：校验、增/列/删/改、事件发布与失败回滚。</summary>
public sealed class PacketNoteServiceTests
{
    private static readonly NoteAnchor Anchor = new(7, ByteViewSource.RawFrame, new ByteRange(10, 4));

    [Fact]
    public async Task Add_ValidatesAnchorAndText_WithoutTouchingStore()
    {
        var store = new FakeNoteStore();
        var service = new PacketNoteService(store);
        var ct = TestContext.Current.CancellationToken;

        var badAnchor = await service.AddAsync(new NoteAnchor(0, ByteViewSource.RawFrame, new ByteRange(0, 1)), "x", ct);
        Assert.False(badAnchor.IsSuccess);
        Assert.Equal("app.note.invalid_anchor", badAnchor.Error!.Code);

        var empty = await service.AddAsync(Anchor, "   ", ct);
        Assert.False(empty.IsSuccess);
        Assert.Equal("app.note.empty_text", empty.Error!.Code);

        var tooLong = await service.AddAsync(Anchor, new string('a', PacketNoteService.MaxTextLength + 1), ct);
        Assert.False(tooLong.IsSuccess);
        Assert.Equal("app.note.text_too_long", tooLong.Error!.Code);

        Assert.Empty(store.Notes);
    }

    [Fact]
    public async Task AddListRemove_PersistNotes_PublishEvents_AndLogMetadataOnly()
    {
        var store = new FakeNoteStore();
        var log = new RingBufferLogSink(minLevel: LogLevel.Trace);
        var bus = new TypedAppEventBus();
        var events = new List<NoteChanged>();
        using var subscription = bus.Subscribe<NoteChanged>((evt, _) =>
        {
            events.Add(evt);
            return ValueTask.CompletedTask;
        });
        var service = new PacketNoteService(store, log, events: bus);
        var ct = TestContext.Current.CancellationToken;

        var added = await service.AddAsync(Anchor, "  keep this range  ", ct);
        Assert.True(added.IsSuccess);
        Assert.Equal("keep this range", added.Value!.Text);
        var changed = Assert.Single(events);
        Assert.False(changed.Deleted);
        Assert.Equal(added.Value.Id, changed.NoteId);
        Assert.Equal(7, changed.PacketId);

        await service.AddAsync(new NoteAnchor(7, ByteViewSource.TransportPayload, new ByteRange(0, 2)), "other source", ct);
        var listed = await service.ListAsync(7, ByteViewSource.RawFrame, ct);
        Assert.True(listed.IsSuccess);
        var only = Assert.Single(listed.Value!);
        Assert.Equal(added.Value.Id, only.Id);
        var queried = await service.QueryAsync(7, ByteViewSource.TransportPayload, ct);
        Assert.True(queried.IsSuccess);
        Assert.Single(queried.Value!);

        var removed = await service.RemoveAsync(added.Value, ct);
        Assert.True(removed.IsSuccess);
        Assert.True(removed.Value);
        Assert.True(events[^1].Deleted);
        Assert.Equal(added.Value.Id, events[^1].NoteId);

        var entries = log.Snapshot();
        Assert.Contains(entries, static entry => entry.EventId == LogEvents.PacketNoteAdded);
        Assert.Contains(entries, static entry => entry.EventId == LogEvents.PacketNoteRemoved);
        Assert.DoesNotContain(entries, static entry => entry.Message.Contains("keep this range", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Remove_UnknownNote_ReturnsNotFound()
    {
        var service = new PacketNoteService(new FakeNoteStore());
        var ct = TestContext.Current.CancellationToken;

        var missing = await service.RemoveAsync(new PacketNote(999, Anchor, "x"), ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);
        Assert.Equal("app.note.not_found", missing.Error.Code);

        var invalid = await service.RemoveAsync(new PacketNote(0, Anchor, "x"), ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("app.note.invalid_id", invalid.Error!.Code);
    }

    [Fact]
    public async Task Update_ReplacesNoteOrKeepsOriginal_WhenAddFails()
    {
        var store = new FakeNoteStore();
        var service = new PacketNoteService(store);
        var ct = TestContext.Current.CancellationToken;

        var added = await service.AddAsync(Anchor, "old", ct);
        var updated = await service.UpdateAsync(added.Value!, "new text", ct);
        Assert.True(updated.IsSuccess);
        Assert.Equal("new text", updated.Value!.Text);
        Assert.NotEqual(added.Value!.Id, updated.Value.Id);
        Assert.Equal("new text", Assert.Single(store.Notes).Text);

        var rejected = await service.UpdateAsync(updated.Value!, "  ", ct);
        Assert.False(rejected.IsSuccess);
        Assert.Equal("app.note.empty_text", rejected.Error!.Code);
        Assert.Equal("new text", Assert.Single(store.Notes).Text);
    }

    [Fact]
    public async Task StoreFailures_MapToStructuredStorageErrors_AndRollbackUpdate()
    {
        var store = new FakeNoteStore();
        var log = new RingBufferLogSink(minLevel: LogLevel.Trace);
        var service = new PacketNoteService(store, log);
        var ct = TestContext.Current.CancellationToken;

        store.FailAdd = true;
        var failedAdd = await service.AddAsync(Anchor, "x", ct);
        Assert.False(failedAdd.IsSuccess);
        Assert.Equal(ErrorKind.Storage, failedAdd.Error!.Kind);
        Assert.Equal("storage.note.write_failed", failedAdd.Error.Code);
        Assert.Contains(log.Snapshot(), static entry => entry.EventId == LogEvents.StorageAuxWriteFailed);

        store.FailAdd = false;
        var added = await service.AddAsync(Anchor, "old", ct);
        store.FailRemoveIds.Add(added.Value!.Id);
        var failedUpdate = await service.UpdateAsync(added.Value, "new", ct);
        Assert.False(failedUpdate.IsSuccess);
        Assert.Equal(ErrorKind.Storage, failedUpdate.Error!.Kind);
        // 旧备注删除失败：新备注回滚，原备注保持不变。
        Assert.Single(store.Notes);
        Assert.Equal(added.Value.Id, store.Notes[0].Id);

        store.FailRemoveIds.Clear();
        store.FailRemoveById = true;
        var failedRemove = await service.RemoveAsync(added.Value, ct);
        Assert.False(failedRemove.IsSuccess);
        Assert.Equal("storage.note.write_failed", failedRemove.Error!.Code);
    }

    private sealed class FakeNoteStore : INoteStore
    {
        private long _nextId;

        public List<PacketNote> Notes { get; } = [];

        public bool FailAdd { get; set; }

        public bool FailRemoveById { get; set; }

        public HashSet<long> FailRemoveIds { get; } = [];

        public ValueTask<long> AddAsync(NoteAnchor anchor, string text, CancellationToken ct)
        {
            if (FailAdd)
            {
                throw new IOException("disk full");
            }

            var id = ++_nextId;
            Notes.Add(new PacketNote(id, anchor, text));
            return ValueTask.FromResult(id);
        }

        public ValueTask<IReadOnlyList<PacketNote>> ListAsync(long packetId, ByteViewSource source, CancellationToken ct)
        {
            IReadOnlyList<PacketNote> result =
            [
                .. Notes.Where(note => note.Anchor.PacketId == packetId && note.Anchor.Source == source),
            ];
            return ValueTask.FromResult(result);
        }

        public ValueTask<bool> RemoveAsync(long noteId, CancellationToken ct)
        {
            if (FailRemoveById || FailRemoveIds.Contains(noteId))
            {
                throw new IOException("disk full");
            }

            return ValueTask.FromResult(Notes.RemoveAll(note => note.Id == noteId) > 0);
        }
    }
}

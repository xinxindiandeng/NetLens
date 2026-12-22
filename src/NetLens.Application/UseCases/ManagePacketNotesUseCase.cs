namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>用例：选区备注的添加与列出（§24.2（11）F243）。备注文本只存 <see cref="INoteStore"/>，日志只记元数据。</summary>
public sealed class ManagePacketNotesUseCase
{
    /// <summary>备注文本上限（编辑条输入框同值）。</summary>
    public const int MaxTextLength = 200;

    private const string Category = "NetLens.Application";

    private readonly INoteStore _store;
    private readonly UseCaseRunner _runner;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly IAppEventBus? _events;

    /// <summary>构造用例。</summary>
    /// <param name="store">备注存储。</param>
    /// <param name="runner">用例执行器。</param>
    /// <param name="log">日志接收器（<c>BIN-1004</c> / <c>STO-2005</c>）。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="events">应用事件总线（可选；变更后发 <see cref="NoteChanged"/> 供界面增量刷新）。</param>
    public ManagePacketNotesUseCase(INoteStore store, UseCaseRunner runner, ILogSink? log = null, IClock? clock = null, IAppEventBus? events = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(runner);
        _store = store;
        _runner = runner;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
        _events = events;
    }

    /// <summary>添加选区备注；文本为空、超长或锚点非法返回校验失败，写入失败返回 <c>STO-2005</c>。</summary>
    /// <param name="anchor">锚点（包 + 来源 + 字节区间）。</param>
    /// <param name="text">用户输入的备注文本。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PacketNote>> AddAsync(NoteAnchor anchor, string? text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return _runner.RunAsync(
            "add-packet-note",
            async token =>
            {
                if (anchor.PacketId <= 0 || anchor.Offset < 0 || anchor.Length <= 0)
                {
                    return Result<PacketNote>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.note.invalid_anchor",
                        $"备注锚点非法：包 {anchor.PacketId}，偏移 {anchor.Offset}，长度 {anchor.Length}。"));
                }

                var content = text?.Trim() ?? string.Empty;
                if (content.Length == 0)
                {
                    return Result<PacketNote>.Failure(new ErrorInfo(ErrorKind.Validation, "app.note.empty_text", "备注不能为空。"));
                }

                if (content.Length > MaxTextLength)
                {
                    return Result<PacketNote>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.note.text_too_long",
                        $"备注最多 {MaxTextLength} 个字符（当前 {content.Length}）。"));
                }

                long id;
                try
                {
                    id = await _store.AddAsync(anchor, content, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // 备注写入失败只影响本次保存（草稿留在编辑条），不回滚包数据
                    _log.Write(new LogEntry(
                        _clock.UtcNow,
                        LogLevel.Warn,
                        Category,
                        LogEvents.StorageAuxWriteFailed,
                        $"备注写入失败：packetId={anchor.PacketId} source={anchor.Source} offset={anchor.Offset} length={anchor.Length} error={ex.GetType().Name}",
                        ex,
                        UserAction: "add-packet-note"));
                    return Result<PacketNote>.Failure(new ErrorInfo(
                        ErrorKind.Storage,
                        "storage.note.write_failed",
                        "备注保存失败，请重试（草稿已保留）。"));
                }

                // BIN-1004：只记位置元数据，不记备注文本
                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Info,
                    Category,
                    LogEvents.PacketNoteAdded,
                    $"选区备注已添加：packetId={anchor.PacketId} source={anchor.Source} offset={anchor.Offset} length={anchor.Length}",
                    UserAction: "add-packet-note"));
                await PublishAsync(new NoteChanged(0, id, anchor.PacketId, Deleted: false, anchor.Source), token).ConfigureAwait(false);
                return Result<PacketNote>.Success(new PacketNote(id, anchor, content));
            },
            ct);
    }

    /// <summary>按「包 + 字节来源」列出备注（切换来源不串备注）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<PacketNote>>> ListAsync(long packetId, ByteViewSource source, CancellationToken ct) =>
        _runner.RunAsync(
            "list-packet-notes",
            async token =>
            {
                if (packetId <= 0)
                {
                    return Result<IReadOnlyList<PacketNote>>.Failure(new ErrorInfo(
                        ErrorKind.Validation,
                        "app.packet.invalid_id",
                        $"包 ID 非法：{packetId}。"));
                }

                var notes = await _store.ListAsync(packetId, source, token).ConfigureAwait(false);
                return Result<IReadOnlyList<PacketNote>>.Success(notes);
            },
            ct);

    /// <summary>删除一条选区备注；不存在返回 NotFound，写入失败返回 <c>STO-2005</c>。成功后发 <see cref="NoteChanged"/>。</summary>
    /// <param name="note">要删除的备注（用其 ID 与锚点定位）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> RemoveAsync(PacketNote note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        return _runner.RunAsync(
            "remove-packet-note",
            async token =>
            {
                if (note.Id <= 0)
                {
                    return Result<bool>.Failure(new ErrorInfo(ErrorKind.Validation, "app.note.invalid_id", $"备注 ID 非法：{note.Id}。"));
                }

                bool removed;
                try
                {
                    removed = await _store.RemoveAsync(note.Id, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    _log.Write(new LogEntry(
                        _clock.UtcNow,
                        LogLevel.Warn,
                        Category,
                        LogEvents.StorageAuxWriteFailed,
                        $"备注删除失败：noteId={note.Id} packetId={note.Anchor.PacketId} error={ex.GetType().Name}",
                        ex,
                        UserAction: "remove-packet-note"));
                    return Result<bool>.Failure(new ErrorInfo(
                        ErrorKind.Storage,
                        "storage.note.write_failed",
                        "备注删除失败，请重试。"));
                }

                if (!removed)
                {
                    return Result<bool>.Failure(new ErrorInfo(ErrorKind.NotFound, "app.note.not_found", $"备注不存在：{note.Id}。"));
                }

                _log.Write(new LogEntry(
                    _clock.UtcNow,
                    LogLevel.Info,
                    Category,
                    LogEvents.PacketNoteRemoved,
                    $"选区备注已删除：noteId={note.Id} packetId={note.Anchor.PacketId} source={note.Anchor.Source}",
                    UserAction: "remove-packet-note"));
                await PublishAsync(new NoteChanged(0, note.Id, note.Anchor.PacketId, Deleted: true, note.Anchor.Source), token).ConfigureAwait(false);
                return Result<bool>.Success(true);
            },
            ct);
    }

    /// <summary>发应用事件 NoteChanged（总线可选，无订阅者也安全）：各页面的字节视图据此按「包 + 来源」增量刷新备注。</summary>
    private async ValueTask PublishAsync(NoteChanged change, CancellationToken ct)
    {
        if (_events is { } events)
        {
            await events.PublishAsync(change, ct).ConfigureAwait(false);
        }
    }
}

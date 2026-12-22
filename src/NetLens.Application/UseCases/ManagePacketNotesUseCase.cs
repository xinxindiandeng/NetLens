namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Services.Notes;

/// <summary>用例：选区备注的添加、列出与删除（§24.2（11）F243）；实际编排放 <see cref="PacketNoteService"/>，用例只做执行边界。</summary>
public sealed class ManagePacketNotesUseCase
{
    /// <summary>备注文本上限（编辑条输入框同值）。</summary>
    public const int MaxTextLength = PacketNoteService.MaxTextLength;

    private readonly PacketNoteService _notes;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例（按存储新建备注服务，保留既有构造签名）。</summary>
    /// <param name="store">备注存储。</param>
    /// <param name="runner">用例执行器。</param>
    /// <param name="log">日志接收器（<c>BIN-1004</c> / <c>STO-2005</c>）。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="events">应用事件总线（可选；变更后发 <see cref="NoteChanged"/> 供界面增量刷新）。</param>
    public ManagePacketNotesUseCase(INoteStore store, UseCaseRunner runner, ILogSink? log = null, IClock? clock = null, IAppEventBus? events = null)
        : this(new PacketNoteService(store, log, clock, events), runner)
    {
    }

    /// <summary>构造用例（注入备注服务）。</summary>
    /// <param name="notes">备注服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ManagePacketNotesUseCase(PacketNoteService notes, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(notes);
        ArgumentNullException.ThrowIfNull(runner);
        _notes = notes;
        _runner = runner;
    }

    /// <summary>添加选区备注；文本为空、超长或锚点非法返回校验失败，写入失败返回 <c>STO-2005</c>。</summary>
    /// <param name="anchor">锚点（包 + 来源 + 字节区间）。</param>
    /// <param name="text">用户输入的备注文本。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<PacketNote>> AddAsync(NoteAnchor anchor, string? text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(anchor);
        return _runner.RunAsync("add-packet-note", token => _notes.AddAsync(anchor, text, token), ct);
    }

    /// <summary>按「包 + 字节来源」列出备注（切换来源不串备注）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<IReadOnlyList<PacketNote>>> ListAsync(long packetId, ByteViewSource source, CancellationToken ct) =>
        _runner.RunAsync("list-packet-notes", token => _notes.ListAsync(packetId, source, token), ct);

    /// <summary>删除一条选区备注；不存在返回 NotFound，写入失败返回 <c>STO-2005</c>。成功后发 <see cref="NoteChanged"/>。</summary>
    /// <param name="note">要删除的备注（用其 ID 与锚点定位）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> RemoveAsync(PacketNote note, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(note);
        return _runner.RunAsync("remove-packet-note", token => _notes.RemoveAsync(note, token), ct);
    }
}

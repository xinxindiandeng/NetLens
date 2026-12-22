namespace NetLens.Kernel.Models;

using NetLens.Kernel.Primitives;

/// <summary>
/// 备注锚点（UI 规范 §24.2 B13）：Hex 选区与文本选区写入**同一** <see cref="ByteRange"/> 坐标，
/// <c>Offset</c> 是当前 <see cref="ByteViewSource"/> 起点相对偏移，不携带字节或明文内容。
/// </summary>
/// <param name="PacketId">包 ID。</param>
/// <param name="Source">字节来源（备注按 <c>PacketId + Source</c> 分组）。</param>
/// <param name="Range">字节区间。</param>
public sealed record NoteAnchor(long PacketId, ByteViewSource Source, ByteRange Range)
{
    /// <summary>区间起始偏移（当前来源 0 起）。</summary>
    public int Offset => Range.Offset;

    /// <summary>区间字节数。</summary>
    public int Length => Range.Length;
}

/// <summary>包备注：用户输入文本 + 锚点；文本只存 <c>INoteStore</c>，不写日志。</summary>
/// <param name="Id">备注 ID。</param>
/// <param name="Anchor">锚点。</param>
/// <param name="Text">备注文本（用户输入）。</param>
public sealed record PacketNote(long Id, NoteAnchor Anchor, string Text);

/// <summary>备注变更事件（添加 / 删除后由用例经 <see cref="NetLens.Kernel.Contracts.IEventBus"/> 发出）：界面按「包 + 来源」增量刷新，不必重载整页。</summary>
/// <param name="PacketId">包 ID。</param>
/// <param name="Source">字节来源。</param>
public sealed record PacketNoteChanged(long PacketId, ByteViewSource Source);

namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;

/// <summary>包备注存储契约（§24.2（11）F243）：只存用户输入文本与字节锚点，不存字节 / 明文。</summary>
public interface INoteStore
{
    /// <summary>新增备注并返回备注 ID。</summary>
    /// <param name="anchor">锚点（包 + 来源 + 字节区间）。</param>
    /// <param name="text">备注文本。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<long> AddAsync(NoteAnchor anchor, string text, CancellationToken ct);

    /// <summary>按「包 + 字节来源」列出备注（按创建顺序）；切换来源不串备注。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<IReadOnlyList<PacketNote>> ListAsync(long packetId, ByteViewSource source, CancellationToken ct);

    /// <summary>删除一条备注；返回是否删到（不存在返回 <c>false</c>）。</summary>
    /// <param name="noteId">备注 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<bool> RemoveAsync(long noteId, CancellationToken ct);
}

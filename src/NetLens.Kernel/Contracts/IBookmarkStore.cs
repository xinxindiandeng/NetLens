namespace NetLens.Kernel.Contracts;

/// <summary>包书签存储契约（F59 书签能力）：按包 ID 切换书签，随包级联删除；只存包 ID 与创建时间，不复制包数据。</summary>
public interface IBookmarkStore
{
    /// <summary>切换包书签状态：未收藏则添加、已收藏则移除，返回切换后的状态。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>切换后是否已加书签（<c>true</c>=已收藏，<c>false</c>=已移除）。</returns>
    /// <exception cref="KeyNotFoundException">包不存在。</exception>
    ValueTask<bool> ToggleAsync(long packetId, CancellationToken ct);

    /// <summary>查询包是否已加书签（包不存在同样返回 <c>false</c>）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<bool> IsBookmarkedAsync(long packetId, CancellationToken ct);
}

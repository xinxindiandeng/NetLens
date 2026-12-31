namespace NetLens.Services.Bookmarks;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 包书签服务（F59 书签能力）：校验包 ID、切换书签并记录写入失败（<c>STO-2005</c>）；
/// 只存包 ID 与创建时间，不复制包字节；界面经用例调用后在下次打开右键菜单时读取真实书签状态。
/// </summary>
public sealed class PacketBookmarkService
{
    private const string Category = "NetLens.Services.Bookmarks";

    private readonly IBookmarkStore _store;
    private readonly ILogSink _log;
    private readonly IClock _clock;

    /// <summary>构造书签服务。</summary>
    /// <param name="store">书签存储。</param>
    /// <param name="log">日志接收器（写入失败记 <c>STO-2005</c>）。</param>
    /// <param name="clock">时钟。</param>
    public PacketBookmarkService(IBookmarkStore store, ILogSink? log = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _log = log ?? NullLogSink.Instance;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>切换包书签状态：包 ID 非法返回校验失败，包不存在返回 NotFound，写入失败记 <c>STO-2005</c> 并返回存储错误。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>成功时值为切换后的状态（<c>true</c>=已收藏）。</returns>
    public async Task<Result<bool>> ToggleAsync(long packetId, CancellationToken ct)
    {
        if (packetId <= 0)
        {
            return Result<bool>.Failure(new ErrorInfo(ErrorKind.Validation, "app.packet.invalid_id", $"包 ID 非法：{packetId}。"));
        }

        try
        {
            var nowBookmarked = await _store.ToggleAsync(packetId, ct).ConfigureAwait(false);
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Info,
                Category,
                LogEvents.PacketBookmarkToggled,
                $"包书签切换：packetId={packetId} bookmarked={(nowBookmarked ? "true" : "false")}",
                UserAction: "toggle-packet-bookmark"));
            return Result<bool>.Success(nowBookmarked);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (KeyNotFoundException)
        {
            return Result<bool>.Failure(new ErrorInfo(ErrorKind.NotFound, "app.packet.not_found", $"包不存在：{packetId}。"));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _log.Write(new LogEntry(
                _clock.UtcNow,
                LogLevel.Warn,
                Category,
                LogEvents.StorageAuxWriteFailed,
                $"书签切换失败：packetId={packetId} error={ex.GetType().Name}",
                ex,
                UserAction: "toggle-packet-bookmark"));
            return Result<bool>.Failure(new ErrorInfo(ErrorKind.Storage, "storage.bookmark.write_failed", "书签保存失败，请重试。"));
        }
    }

    /// <summary>查询包是否已加书签；包 ID 非法返回校验失败，读取失败返回存储错误。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    /// <returns>成功时值为是否已加书签。</returns>
    public async Task<Result<bool>> IsBookmarkedAsync(long packetId, CancellationToken ct)
    {
        if (packetId <= 0)
        {
            return Result<bool>.Failure(new ErrorInfo(ErrorKind.Validation, "app.packet.invalid_id", $"包 ID 非法：{packetId}。"));
        }

        try
        {
            return Result<bool>.Success(await _store.IsBookmarkedAsync(packetId, ct).ConfigureAwait(false));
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
                $"书签查询失败：packetId={packetId} error={ex.GetType().Name}",
                ex,
                UserAction: "query-packet-bookmark"));
            return Result<bool>.Failure(new ErrorInfo(ErrorKind.Storage, "storage.bookmark.read_failed", "书签状态读取失败。"));
        }
    }
}

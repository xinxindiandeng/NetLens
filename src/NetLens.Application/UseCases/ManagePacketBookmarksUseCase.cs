namespace NetLens.Application.UseCases;

using NetLens.Application.Common;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Bookmarks;

/// <summary>用例：包书签切换与状态查询（F59 书签能力）；实际校验与存储写入在 <see cref="PacketBookmarkService"/>，用例只做执行边界。</summary>
public sealed class ManagePacketBookmarksUseCase
{
    private readonly PacketBookmarkService _bookmarks;
    private readonly UseCaseRunner _runner;

    /// <summary>构造用例（按存储新建书签服务）。</summary>
    /// <param name="store">书签存储。</param>
    /// <param name="runner">用例执行器。</param>
    /// <param name="log">日志接收器（失败记 <c>STO-2005</c>）。</param>
    /// <param name="clock">时钟。</param>
    public ManagePacketBookmarksUseCase(IBookmarkStore store, UseCaseRunner runner, ILogSink? log = null, IClock? clock = null)
        : this(new PacketBookmarkService(store, log, clock), runner)
    {
    }

    /// <summary>构造用例（注入书签服务）。</summary>
    /// <param name="bookmarks">书签服务。</param>
    /// <param name="runner">用例执行器。</param>
    public ManagePacketBookmarksUseCase(PacketBookmarkService bookmarks, UseCaseRunner runner)
    {
        ArgumentNullException.ThrowIfNull(bookmarks);
        ArgumentNullException.ThrowIfNull(runner);
        _bookmarks = bookmarks;
        _runner = runner;
    }

    /// <summary>切换包书签：返回切换后的状态（<c>true</c>=已收藏）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> ToggleAsync(long packetId, CancellationToken ct) =>
        _runner.RunAsync("toggle-packet-bookmark", token => _bookmarks.ToggleAsync(packetId, token), ct);

    /// <summary>查询包是否已加书签。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<Result<bool>> IsBookmarkedAsync(long packetId, CancellationToken ct) =>
        _runner.RunAsync("query-packet-bookmark", token => _bookmarks.IsBookmarkedAsync(packetId, token), ct);
}

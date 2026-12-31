namespace NetLens.UI;

using NetLens.Application.UseCases;
using NetLens.Kernel.Errors;
using NetLens.UI.Services;

/// <summary>包书签的界面侧公共入口：读取当前状态、切换并提示失败；三个页面的右键菜单 hook 共用。</summary>
internal static class PacketBookmarkUi
{
    /// <summary>读取包的当前书签状态；用例未接入或读取失败时按未收藏处理。</summary>
    /// <param name="bookmarks">包书签用例（可空）。</param>
    /// <param name="packetId">包 ID。</param>
    public static async Task<bool> IsBookmarkedAsync(ManagePacketBookmarksUseCase? bookmarks, long packetId)
    {
        if (bookmarks is null || packetId <= 0)
        {
            return false;
        }

        var result = await bookmarks.IsBookmarkedAsync(packetId, CancellationToken.None).ConfigureAwait(true);
        return result.IsSuccess && result.Value;
    }

    /// <summary>切换包书签：失败时提示并返回 <c>null</c>；成功返回切换后的状态（<c>true</c>=已收藏）。</summary>
    /// <param name="bookmarks">包书签用例（可空）。</param>
    /// <param name="notifications">通知中心（失败提示）。</param>
    /// <param name="packetId">包 ID。</param>
    public static async Task<bool?> ToggleAsync(ManagePacketBookmarksUseCase? bookmarks, INotificationService notifications, long packetId)
    {
        ArgumentNullException.ThrowIfNull(notifications);
        if (bookmarks is null)
        {
            notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, "书签功能尚未接入。");
            return null;
        }

        var result = await bookmarks.ToggleAsync(packetId, CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            notifications.Show(UiNotificationLevel.Warning, LogEvents.StorageAuxWriteFailed, result.Error?.Message ?? "书签切换失败，请重试。");
            return null;
        }

        return result.Value;
    }
}

namespace NetLens.UI;

using System.Globalization;

/// <summary>
/// 上次选中包详情的记忆：会话 ID + 包 ID + 详情窗口是否打开，落盘后由下次启动恢复（会话管理页自动开窗）。
/// 关闭窗口也写一条（<see cref="Snapshot.Open"/> = <c>false</c>），避免「上次明明关了」下次又弹出来。
/// </summary>
internal static class UiDetailMemory
{
    /// <summary>记忆内容。</summary>
    /// <param name="SessionId">会话 ID。</param>
    /// <param name="PacketId">包 ID。</param>
    /// <param name="Open">上次退出时详情窗口是否打开。</param>
    internal readonly record struct Snapshot(long SessionId, long PacketId, bool Open);

    private static string FilePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NetLens",
        "ui-detail.txt");

    /// <summary>读取记忆；文件缺失或脏值回 <c>null</c>（当作没有记忆）。</summary>
    public static Snapshot? Load()
    {
        try
        {
            var path = FilePath;
            return File.Exists(path) ? Parse(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>记忆当前详情（会话 / 包未知时不写，不覆盖上一条有效记录；落盘失败不影响本次运行）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="packetId">包 ID。</param>
    /// <param name="open">详情窗口是否打开。</param>
    public static void Save(long? sessionId, long? packetId, bool open)
    {
        if (sessionId is not > 0 || packetId is not > 0)
        {
            return;
        }

        try
        {
            var path = FilePath;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(path, $"{sessionId.Value}|{packetId.Value}|{(open ? 1 : 0)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // 偏好落盘失败只影响下次启动的自动开窗。
        }
    }

    /// <summary>解析 <c>会话|包|开</c> 文本；格式或取值不合法回 <c>null</c>。</summary>
    /// <param name="text">文件内容。</param>
    internal static Snapshot? Parse(string text)
    {
        var parts = (text ?? string.Empty).Trim().Split('|');
        return parts.Length == 3
            && long.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var sessionId) && sessionId > 0
            && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var packetId) && packetId > 0
            && parts[2] is "0" or "1"
            ? new Snapshot(sessionId, packetId, parts[2] == "1")
            : null;
    }
}

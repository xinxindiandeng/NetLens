namespace NetLens.Services.WeChat;

/// <summary>微信/小程序数据目录解析：会话库同目录下 <c>data/wechat</c>（规范 §10.1）。</summary>
public static class WeChatDataDirectory
{
    /// <summary>由会话库路径推导微信数据根目录（<c>{dbDir}/data/wechat</c>）。</summary>
    /// <param name="databasePath">SQLite 会话库路径。</param>
    public static string ForDatabase(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        var root = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        var baseDir = string.IsNullOrEmpty(root) ? AppContext.BaseDirectory : root;
        return Path.Combine(baseDir, "data", "wechat");
    }
}

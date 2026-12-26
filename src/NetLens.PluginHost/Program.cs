using System.Text.Json;

namespace NetLens.PluginHost;

/// <summary>
/// 进程外插件宿主入口：从标准输入逐行读取 JSON 请求（<c>id</c> / <c>method</c> / 参数），
/// 向标准输出写回单行 JSON 响应（<c>id</c> / <c>ok</c> / <c>result</c> 或 <c>error</c>）。
/// 方法：<c>ping</c> / <c>load</c>（校验 plugin.json 存在）/ <c>unload</c> / <c>shutdown</c>。
/// 当前不加载程序集、不执行插件代码（进程外执行待后续批次）。
/// </summary>
public static class Program
{
    /// <summary>入口：运行协议循环直到 EOF 或 <c>shutdown</c>。</summary>
    /// <param name="args">命令行参数（未使用）。</param>
    public static int Main(string[] args)
    {
        _ = args;
        var loaded = new Dictionary<string, string>(StringComparer.Ordinal);
        string? line;
        while ((line = Console.In.ReadLine()) is not null)
        {
            var shouldExit = HandleLine(line, loaded, Console.Out);
            if (shouldExit)
            {
                return 0;
            }
        }

        return 0;
    }

    /// <summary>处理一行请求并写出响应；返回 <c>true</c> 表示收到 <c>shutdown</c>。</summary>
    /// <param name="line">请求 JSON。</param>
    /// <param name="loaded">已登记插件（插件 ID → 目录）。</param>
    /// <param name="output">标准输出。</param>
    public static bool HandleLine(string line, IDictionary<string, string> loaded, TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        ArgumentNullException.ThrowIfNull(output);
        long? id = null;
        string response;
        var exit = false;
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new FormatException("请求必须是 JSON 对象。");
            }

            if (root.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.Number && idElement.TryGetInt64(out var parsedId))
            {
                id = parsedId;
            }

            var method = root.TryGetProperty("method", out var methodElement) && methodElement.ValueKind == JsonValueKind.String
                ? methodElement.GetString() ?? string.Empty
                : string.Empty;
            switch (method)
            {
                case "ping":
                    response = Ok(id, "pong");
                    break;
                case "load":
                    response = Load(root, id, loaded);
                    break;
                case "unload":
                    var unloadId = ReadString(root, "pluginId");
                    response = unloadId.Length > 0 && loaded.Remove(unloadId) ? Ok(id, "unloaded") : Error(id, "插件未加载或参数为空。");
                    break;
                case "shutdown":
                    response = Ok(id, "bye");
                    exit = true;
                    break;
                default:
                    response = Error(id, $"未知方法：{method}");
                    break;
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException)
        {
            response = Error(id, $"请求解析失败：{ex.Message}");
        }

        output.WriteLine(response);
        output.Flush();
        return exit;
    }

    private static string Load(JsonElement root, long? id, IDictionary<string, string> loaded)
    {
        var pluginId = ReadString(root, "pluginId");
        var directory = ReadString(root, "directory");
        if (pluginId.Length == 0 || directory.Length == 0)
        {
            return Error(id, "load 需要 pluginId 与 directory。");
        }

        if (!Directory.Exists(directory))
        {
            return Error(id, $"插件目录不存在：{directory}");
        }

        var manifest = Path.Combine(directory, "plugin.json");
        if (!File.Exists(manifest))
        {
            return Error(id, "插件目录缺少 plugin.json。");
        }

        loaded[pluginId] = directory;
        return Ok(id, "loaded");
    }

    private static string ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var element) && element.ValueKind == JsonValueKind.String
            ? element.GetString() ?? string.Empty
            : string.Empty;

    private static string Ok(long? id, string result) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["id"] = id, ["ok"] = true, ["result"] = result });

    private static string Error(long? id, string error) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["id"] = id, ["ok"] = false, ["error"] = error });
}

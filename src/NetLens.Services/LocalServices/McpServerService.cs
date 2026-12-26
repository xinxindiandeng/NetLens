namespace NetLens.Services.LocalServices;

using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Toolbox;

/// <summary>MCP 工具清单项（UI 规范 §26.4.18）。</summary>
/// <param name="Name">工具名。</param>
/// <param name="Description">用途说明。</param>
public sealed record McpToolInfo(string Name, string Description);

/// <summary>MCP 客户端配置片段导出（只生成 JSON 文本，不直接修改 IDE / 客户端配置）。</summary>
public static class McpConfigExporter
{
    /// <summary>生成 <c>mcp.json</c> 片段。</summary>
    /// <param name="port">本地服务端口。</param>
    /// <param name="serverName">服务名（缺省 <c>netlens</c>）。</param>
    public static string Export(int port, string serverName = "netlens")
    {
        var name = string.IsNullOrWhiteSpace(serverName) ? "netlens" : serverName.Trim();
        var url = $"http://127.0.0.1:{port}/mcp";
        return "{\n  \"mcpServers\": {\n    " + McpServerService.JsonString(name) + ": {\n      \"type\": \"http\",\n      \"url\": " + McpServerService.JsonString(url) + "\n    }\n  }\n}";
    }
}

/// <summary>
/// 本地 MCP 服务（UI 规范 §26.4.18 / <c>McpServerHost</c> 最小落地）：回环 HTTP JSON-RPC 2.0，
/// 支持 <c>initialize</c> / <c>ping</c> / <c>tools/list</c> / <c>tools/call</c>，内置只读工具
/// （健康检查、协议工具箱目录、执行协议工具箱本地计算）。只监听回环、不联网、不提供写操作。
/// </summary>
public sealed class McpServerService : IDisposable
{
    /// <summary>面板允许的最小端口。</summary>
    public const int MinPort = 1024;

    /// <summary>面板允许的最大端口。</summary>
    public const int MaxPort = 65535;

    /// <summary>默认监听端口。</summary>
    public const int DefaultPort = 17322;

    private const string ProtocolVersion = "2025-03-26";
    private const string EndpointPath = "/mcp";
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly LoopbackHttpListener _listener;

    /// <summary>构造 MCP 服务。</summary>
    public McpServerService()
    {
        _listener = new LoopbackHttpListener(Handle);
    }

    /// <summary>内置只读工具清单。</summary>
    public static IReadOnlyList<McpToolInfo> ToolCatalog { get; } =
    [
        new("netlens_health", "健康检查：返回服务状态与版本"),
        new("netlens_tool_catalog", "列出协议工具箱的 37 项本地工具（标识 / 名称 / 分类 / 是否可用）"),
        new("netlens_run_tool", "执行协议工具箱中的一项本地计算工具（参数 toolId + input，只读、不联网）"),
    ];

    /// <summary>帮助说明（本地静态文本，不加载远程页面）。</summary>
    public static string HelpText { get; } =
        "本地 MCP 服务（JSON-RPC 2.0 over HTTP）\n"
        + "- 端点：POST http://127.0.0.1:<端口>/mcp\n"
        + "- 支持方法：initialize、ping、tools/list、tools/call\n"
        + "- 内置只读工具：netlens_health（健康检查）、netlens_tool_catalog（协议工具箱目录）、netlens_run_tool（执行协议工具箱本地计算）\n"
        + "- 只监听回环地址、不联网；不提供抓包 / 改包 / 文件写入等写操作。\n"
        + "- 客户端配置：复制 mcp.json 片段到你的 MCP 客户端（本工具不直接修改 IDE 配置）。";

    /// <summary>是否正在监听。</summary>
    public bool IsRunning => _listener.IsRunning;

    /// <summary>实际监听端口（未运行时为 0）。</summary>
    public int Port => _listener.Port;

    /// <summary>当前连接地址（未运行时为提示文本）。</summary>
    public string ConnectionUrl => IsRunning ? $"http://127.0.0.1:{Port}{EndpointPath}" : "（服务未启动）";

    /// <summary>启动服务并返回实际监听端口。</summary>
    /// <param name="port">监听端口：0 表示系统自动分配（测试 / 自检），其余必须为 1024–65535。</param>
    public int Start(int port)
    {
        if (port != 0 && port is < MinPort or > MaxPort)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "mcp.invalid_port", "端口必须在 1024–65535 之间（0 表示自动分配）。"));
        }

        if (IsRunning)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "mcp.already_running", "MCP 服务已在运行。"));
        }

        return _listener.Start(port, IPAddress.Loopback);
    }

    /// <summary>停止服务（幂等）。</summary>
    public void Stop() => _listener.Stop();

    /// <summary>生成 <c>mcp.json</c> 片段（未启动时按默认端口生成示例，启动后按实际端口生成）。</summary>
    public string BuildConfigJson() => McpConfigExporter.Export(IsRunning ? Port : DefaultPort);

    /// <inheritdoc />
    public void Dispose() => _listener.Dispose();

    private LoopbackHttpResponse Handle(LoopbackHttpRequest request)
    {
        if (!string.Equals(request.Path, EndpointPath, StringComparison.OrdinalIgnoreCase))
        {
            return LoopbackHttpResponse.Json("{\"error\":\"not_found\",\"message\":\"MCP 端点为 POST /mcp。\"}", 404);
        }

        if (!string.Equals(request.Method, "POST", StringComparison.Ordinal))
        {
            return LoopbackHttpResponse.Json("{\"error\":\"method_not_allowed\",\"message\":\"MCP 端点仅接受 POST JSON-RPC 请求。\"}", 405);
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(request.Body);
        }
        catch (JsonException)
        {
            return RpcError("null", -32700, "JSON 解析失败：请求体不是合法 JSON。");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return RpcError("null", -32600, "无效请求：JSON-RPC 报文必须是对象。");
            }

            var idRaw = root.TryGetProperty("id", out var idElement) ? idElement.GetRawText() : "null";
            if (!root.TryGetProperty("method", out var methodElement) || methodElement.ValueKind != JsonValueKind.String)
            {
                return RpcError(idRaw, -32600, "无效请求：缺少字符串 method。");
            }

            var method = methodElement.GetString() ?? string.Empty;
            var hasParams = root.TryGetProperty("params", out var paramsElement);
            return method switch
            {
                "initialize" => RpcResult(idRaw, BuildInitializeResult()),
                "notifications/initialized" => new LoopbackHttpResponse(202, "application/json; charset=utf-8", string.Empty),
                "ping" => RpcResult(idRaw, "{}"),
                "tools/list" => RpcResult(idRaw, BuildToolsListResult()),
                "tools/call" => CallTool(idRaw, hasParams ? paramsElement : default),
                _ => RpcError(idRaw, -32601, $"未知方法：{method}"),
            };
        }
    }

    private static LoopbackHttpResponse CallTool(string idRaw, JsonElement parameters)
    {
        if (parameters.ValueKind != JsonValueKind.Object
            || !parameters.TryGetProperty("name", out var nameElement)
            || nameElement.ValueKind != JsonValueKind.String)
        {
            return RpcError(idRaw, -32602, "无效参数：tools/call 需要 params.name。");
        }

        var name = nameElement.GetString() ?? string.Empty;
        var arguments = parameters.TryGetProperty("arguments", out var args) && args.ValueKind == JsonValueKind.Object ? args : default;
        switch (name)
        {
            case "netlens_health":
                return RpcResult(idRaw, ToolResult($"{{\"status\":\"ok\",\"service\":\"netlens\",\"version\":{JsonString(ServiceVersion())}}}", isError: false));
            case "netlens_tool_catalog":
                return RpcResult(idRaw, ToolResult(BuildToolCatalogJson(), isError: false));
            case "netlens_run_tool":
                return RpcResult(idRaw, RunTool(arguments));
            default:
                return RpcError(idRaw, -32602, $"未知工具：{name}");
        }
    }

    private static string RunTool(JsonElement arguments)
    {
        if (arguments.ValueKind != JsonValueKind.Object
            || !arguments.TryGetProperty("toolId", out var toolElement)
            || toolElement.ValueKind != JsonValueKind.String
            || !arguments.TryGetProperty("input", out var inputElement)
            || inputElement.ValueKind != JsonValueKind.String)
        {
            return ToolResult("缺少参数：需要字符串 toolId 与 input。", isError: true);
        }

        try
        {
            var output = ProtocolToolbox.Execute(toolElement.GetString() ?? string.Empty, inputElement.GetString() ?? string.Empty);
            return ToolResult(output, isError: false);
        }
        catch (FormatException ex)
        {
            return ToolResult(ex.Message, isError: true);
        }
        catch (NetLensException ex)
        {
            return ToolResult(ex.Error.Message, isError: true);
        }
    }

    private static string BuildInitializeResult() =>
        $"{{\"protocolVersion\":\"{ProtocolVersion}\",\"capabilities\":{{\"tools\":{{}}}},\"serverInfo\":{{\"name\":\"netlens\",\"version\":{JsonString(ServiceVersion())}}}}}";

    private static string BuildToolsListResult()
    {
        var builder = new StringBuilder("{\"tools\":[");
        builder.Append("{\"name\":\"netlens_health\",\"description\":")
            .Append(JsonString(ToolCatalog[0].Description))
            .Append(",\"inputSchema\":{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}},");
        builder.Append("{\"name\":\"netlens_tool_catalog\",\"description\":")
            .Append(JsonString(ToolCatalog[1].Description))
            .Append(",\"inputSchema\":{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}},");
        builder.Append("{\"name\":\"netlens_run_tool\",\"description\":")
            .Append(JsonString(ToolCatalog[2].Description))
            .Append(",\"inputSchema\":{\"type\":\"object\",\"properties\":{\"toolId\":{\"type\":\"string\",\"description\":\"协议工具箱工具标识，如 hex / base64\"},\"input\":{\"type\":\"string\",\"description\":\"工具输入（Hex 或文本）\"}},\"required\":[\"toolId\",\"input\"],\"additionalProperties\":false}}");
        return builder.Append("]}").ToString();
    }

    private static string BuildToolCatalogJson()
    {
        var builder = new StringBuilder("{\"count\":");
        var tools = ProtocolToolCatalog.All;
        builder.Append(tools.Count).Append(",\"tools\":[");
        for (var i = 0; i < tools.Count; i++)
        {
            var tool = tools[i];
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append("{\"id\":").Append(JsonString(tool.Id))
                .Append(",\"name\":").Append(JsonString(tool.Name))
                .Append(",\"family\":").Append(JsonString(tool.Family))
                .Append(",\"implemented\":").Append(tool.Implemented ? "true" : "false")
                .Append('}');
        }

        return builder.Append("]}").ToString();
    }

    private static string ToolResult(string text, bool isError) =>
        $"{{\"content\":[{{\"type\":\"text\",\"text\":{JsonString(text)}}}],\"isError\":{(isError ? "true" : "false")}}}";

    private static LoopbackHttpResponse RpcResult(string idRaw, string resultJson) =>
        LoopbackHttpResponse.Json($"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"result\":{resultJson}}}");

    private static LoopbackHttpResponse RpcError(string idRaw, int code, string message) =>
        LoopbackHttpResponse.Json(
            $"{{\"jsonrpc\":\"2.0\",\"id\":{idRaw},\"error\":{{\"code\":{code},\"message\":{JsonString(message)}}}}}");

    private static string ServiceVersion() => typeof(McpServerService).Assembly.GetName().Version?.ToString() ?? "0.0.0";

    internal static string JsonString(string value) => JsonSerializer.Serialize(value, JsonOptions);
}

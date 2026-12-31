namespace NetLens.Services.LocalServices;

using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Toolbox;

/// <summary>本地 API 端点目录项（UI 规范 §26.4.15）。</summary>
/// <param name="Method">HTTP 方法。</param>
/// <param name="Path">端点路径。</param>
/// <param name="Summary">用途说明。</param>
/// <param name="Example">请求示例（不含 token）。</param>
public sealed record ApiEndpointInfo(string Method, string Path, string Summary, string Example);

/// <summary>本地 API 请求日志（最近 50 条；只记端点 / 状态码 / 耗时，不记载荷与 token）。</summary>
/// <param name="At">完成时间（UTC）。</param>
/// <param name="Method">HTTP 方法。</param>
/// <param name="Path">请求路径（不含查询串）。</param>
/// <param name="StatusCode">响应状态码。</param>
/// <param name="ElapsedMs">处理耗时（毫秒）。</param>
public sealed record ApiRequestLogEntry(DateTimeOffset At, string Method, string Path, int StatusCode, double ElapsedMs);

/// <summary>
/// 本地 HTTP API 服务（UI 规范 §26.4.15 / 主文档 <c>ApiHost</c> 最小落地）：
/// 回环监听 + 只读端点（健康检查 / 协议工具目录 / 版本）+ 可选 Bearer Token + 最近 50 条请求日志。
/// 只读、不联网；Token 仅保存在本次进程内存（不落盘），<see cref="HasToken"/> 只回布尔值。
/// </summary>
public sealed class LocalApiService : IDisposable
{
    /// <summary>面板允许的最小端口。</summary>
    public const int MinPort = 1024;

    /// <summary>面板允许的最大端口。</summary>
    public const int MaxPort = 65535;

    /// <summary>默认监听端口。</summary>
    public const int DefaultPort = 17321;

    private const int MaxRequestLog = 50;
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly LoopbackHttpListener _listener;
    private readonly IClock _clock;
    private readonly object _sync = new();
    private readonly Queue<ApiRequestLogEntry> _log = new();
    private string? _token;

    /// <summary>构造本地 API 服务。</summary>
    /// <param name="clock">时钟（可选）。</param>
    public LocalApiService(IClock? clock = null)
    {
        _clock = clock ?? SystemClock.Instance;
        _listener = new LoopbackHttpListener(Handle, OnCompleted);
    }

    /// <summary>内置端点目录（按展示顺序）。</summary>
    public static IReadOnlyList<ApiEndpointInfo> EndpointCatalog { get; } =
    [
        new("GET", "/api/v1/health", "健康检查：服务状态与 UTC 时间", "curl http://127.0.0.1:17321/api/v1/health"),
        new("GET", "/api/v1/tools", "协议工具箱目录（37 项本地工具）", "curl http://127.0.0.1:17321/api/v1/tools"),
        new("GET", "/api/v1/version", "版本与运行时信息", "curl http://127.0.0.1:17321/api/v1/version"),
    ];

    /// <summary>是否正在监听。</summary>
    public bool IsRunning => _listener.IsRunning;

    /// <summary>实际监听端口（未运行时为 0）。</summary>
    public int Port => _listener.Port;

    /// <summary>是否只监听回环地址（默认 <c>true</c>）。</summary>
    public bool LoopbackOnly { get; private set; } = true;

    /// <summary>是否已设置 Token（只回布尔值，不返回历史 Token）。</summary>
    public bool HasToken
    {
        get
        {
            lock (_sync)
            {
                return _token is not null;
            }
        }
    }

    /// <summary>启动服务并返回实际监听端口。</summary>
    /// <param name="port">监听端口：0 表示系统自动分配（测试 / 自检），其余必须为 1024–65535。</param>
    /// <param name="loopbackOnly">是否只监听回环地址；<c>false</c> 时监听所有网卡，调用方必须已取得用户显式确认。</param>
    public int Start(int port, bool loopbackOnly = true)
    {
        if (port != 0 && port is < MinPort or > MaxPort)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "api.invalid_port", "端口必须在 1024–65535 之间（0 表示自动分配）。"));
        }

        if (IsRunning)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "api.already_running", "本地 API 服务已在运行。"));
        }

        var actual = _listener.Start(port, loopbackOnly ? IPAddress.Loopback : IPAddress.Any);
        LoopbackOnly = loopbackOnly;
        return actual;
    }

    /// <summary>停止服务（排空并释放端口，幂等）。</summary>
    public void Stop() => _listener.Stop();

    /// <summary>生成新的随机 Token 并返回一次（仅保存在本次进程内存；之后只暴露 <see cref="HasToken"/>）。</summary>
    public string GenerateToken()
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        lock (_sync)
        {
            _token = token;
        }

        return token;
    }

    /// <summary>清除 Token（清除后请求不再要求鉴权）。</summary>
    public void ClearToken()
    {
        lock (_sync)
        {
            _token = null;
        }
    }

    /// <summary>取最近请求日志快照（最新在前，最多 50 条）。</summary>
    public IReadOnlyList<ApiRequestLogEntry> SnapshotLogs()
    {
        lock (_sync)
        {
            return [.. _log.Reverse()];
        }
    }

    /// <summary>清空请求日志。</summary>
    public void ClearLogs()
    {
        lock (_sync)
        {
            _log.Clear();
        }
    }

    /// <summary>生成示例代码（含当前端口或默认端口，不含 token）。</summary>
    /// <param name="language">示例语言：<c>python</c> 或 <c>csharp</c>。</param>
    public string BuildExample(string language)
    {
        var port = IsRunning ? Port : DefaultPort;
        var baseUrl = $"http://127.0.0.1:{port}";
        if (string.Equals(language, "csharp", StringComparison.OrdinalIgnoreCase))
        {
            return $"using System.Net.Http;\n\n"
                + $"using var http = new HttpClient {{ BaseAddress = new Uri(\"{baseUrl}\") }};\n"
                + "// 如已启用 Token，请附加请求头：Authorization: Bearer <token>\n"
                + "var json = await http.GetStringAsync(\"/api/v1/health\");\n"
                + "Console.WriteLine(json);";
        }

        return "import urllib.request\n\n"
            + $"base = \"{baseUrl}\"\n"
            + "# 如已启用 Token，请附加请求头：Authorization: Bearer <token>\n"
            + "with urllib.request.urlopen(base + \"/api/v1/health\") as response:\n"
            + "    print(response.read().decode(\"utf-8\"))";
    }

    /// <inheritdoc />
    public void Dispose() => _listener.Dispose();

    private LoopbackHttpResponse Handle(LoopbackHttpRequest request)
    {
        if (!string.Equals(request.Method, "GET", StringComparison.Ordinal))
        {
            return LoopbackHttpResponse.Json("{\"error\":\"method_not_allowed\",\"message\":\"本地 API 仅支持 GET 只读端点。\"}", 405);
        }

        if (!IsAuthorized(request))
        {
            return LoopbackHttpResponse.Json("{\"error\":\"unauthorized\",\"message\":\"缺少或无效的 API Token（Authorization: Bearer <token>）。\"}", 401);
        }

        return request.Path switch
        {
            "/api/v1/health" => LoopbackHttpResponse.Json(
                $"{{\"status\":\"ok\",\"service\":\"netlens\",\"time\":\"{JsonString(_clock.UtcNow.ToString("O"))}\"}}"),
            "/api/v1/tools" => LoopbackHttpResponse.Json(BuildToolsJson()),
            "/api/v1/version" => LoopbackHttpResponse.Json(BuildVersionJson()),
            _ => LoopbackHttpResponse.Json("{\"error\":\"not_found\",\"message\":\"未知端点；可用端点见 API 面板的接口目录。\"}", 404),
        };
    }

    private bool IsAuthorized(LoopbackHttpRequest request)
    {
        string? expected;
        lock (_sync)
        {
            expected = _token;
        }

        if (expected is null)
        {
            return true;
        }

        if (request.Headers.TryGetValue("Authorization", out var authorization)
            && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
            && TokenEquals(authorization["Bearer ".Length..].Trim(), expected))
        {
            return true;
        }

        if (request.Headers.TryGetValue("X-Api-Token", out var headerToken)
            && TokenEquals(headerToken.Trim(), expected))
        {
            return true;
        }

        return request.Query.Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(static pair => pair.Split('=', 2))
            .Any(parts => parts.Length == 2
                && string.Equals(parts[0], "token", StringComparison.OrdinalIgnoreCase)
                && TokenEquals(parts[1], expected));
    }

    /// <summary>审计 AUD-06：Token 比较使用常量时间实现，避免按字符提前返回造成可测量的时序差异。</summary>
    private static bool TokenEquals(string candidate, string expected)
    {
        var left = Encoding.UTF8.GetBytes(candidate);
        var right = Encoding.UTF8.GetBytes(expected);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    private void OnCompleted(LoopbackHttpRequest request, LoopbackHttpResponse response, double elapsedMs)
    {
        lock (_sync)
        {
            _log.Enqueue(new ApiRequestLogEntry(_clock.UtcNow, request.Method, request.Path, response.StatusCode, Math.Round(elapsedMs, 2)));
            while (_log.Count > MaxRequestLog)
            {
                _log.Dequeue();
            }
        }
    }

    private static string BuildToolsJson()
    {
        var builder = new StringBuilder();
        var definitions = ProtocolToolCatalog.All;
        builder.Append("{\"count\":").Append(definitions.Count).Append(",\"tools\":[");
        for (var i = 0; i < definitions.Count; i++)
        {
            var definition = definitions[i];
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append("{\"id\":").Append(JsonString(definition.Id))
                .Append(",\"name\":").Append(JsonString(definition.Name))
                .Append(",\"family\":").Append(JsonString(definition.Family))
                .Append(",\"implemented\":").Append(definition.Implemented ? "true" : "false")
                .Append('}');
        }

        return builder.Append("]}").ToString();
    }

    private static string BuildVersionJson()
    {
        var version = typeof(LocalApiService).Assembly.GetName().Version?.ToString() ?? "0.0.0";
        return $"{{\"version\":{JsonString(version)},\"runtime\":{JsonString(RuntimeInformation.FrameworkDescription)}}}";
    }

    private static string JsonString(string value) => JsonSerializer.Serialize(value, JsonOptions);
}

namespace NetLens.Modules.Ai;

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>
/// OpenAI 兼容 Provider（M13）：向 <c>{BaseUrl}/chat/completions</c> 发送单轮对话请求并解析 <c>choices[0].message.content</c>。
/// 仅在用户配置并主动提问 / 测试时联网；失败不抛异常，而是返回 <see cref="AiAnswer.FromAi"/> 为 <c>false</c> 且带
/// <c>AI-2001</c> 的回答，由上层路由器统一降级离线；不记录提示词与 API Key。
/// </summary>
public sealed class OpenAiCompatibleProvider : IAiEngine
{
    private const int ErrorSnippetChars = 200;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly string _baseUrl;
    private readonly string _model;
    private readonly string? _apiKey;
    private readonly HttpClient? _httpClient;
    private readonly TimeSpan _timeout;

    /// <summary>构造 Provider。</summary>
    /// <param name="id">Provider 标识（仅用于错误说明）。</param>
    /// <param name="baseUrl">OpenAI 兼容根地址（<c>http</c> 或 <c>https</c>）。</param>
    /// <param name="model">模型标识。</param>
    /// <param name="apiKey">API Key（可空；非空时加 <c>Authorization: Bearer</c>）。</param>
    /// <param name="httpClient">可注入的 HTTP 客户端（测试用；为空时每次请求创建临时客户端）。</param>
    /// <param name="timeout">请求超时（缺省 60 秒；仅自建客户端时生效）。</param>
    public OpenAiCompatibleProvider(
        string id,
        string baseUrl,
        string model,
        string? apiKey = null,
        HttpClient? httpClient = null,
        TimeSpan? timeout = null)
    {
        Id = string.IsNullOrWhiteSpace(id) ? "provider" : id.Trim();
        _baseUrl = (baseUrl ?? string.Empty).Trim();
        _model = (model ?? string.Empty).Trim();
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        _httpClient = httpClient;
        _timeout = timeout ?? TimeSpan.FromSeconds(60);
    }

    /// <summary>Provider 标识。</summary>
    public string Id { get; }

    /// <summary>模型标识。</summary>
    public string Model => _model;

    /// <summary>请求地址（<c>{BaseUrl}/chat/completions</c>）。</summary>
    public string Endpoint => _baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
        ? _baseUrl
        : _baseUrl.TrimEnd('/') + "/chat/completions";

    /// <inheritdoc />
    public async Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        ct.ThrowIfCancellationRequested();

        var body = JsonSerializer.Serialize(
            new ChatRequest(
                _model,
                [new ChatMessage("user", question.Prompt ?? string.Empty)],
                question.MaxTokens,
                Stream: false),
            JsonOptions);

        var owned = _httpClient is null ? new HttpClient { Timeout = _timeout } : null;
        var client = _httpClient ?? owned!;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            if (_apiKey is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _apiKey);
            }

            using var response = await client.SendAsync(request, ct).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return Degrade($"Provider「{Id}」返回 HTTP {(int)response.StatusCode}：{Snippet(text)}");
            }

            return ParseResponse(text);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Degrade($"Provider「{Id}」请求超时（{_timeout.TotalSeconds:F0} 秒），已降级离线回退。");
        }
        catch (HttpRequestException ex)
        {
            return Degrade($"Provider「{Id}」网络错误：{ex.Message}");
        }
        catch (JsonException)
        {
            return Degrade($"Provider「{Id}」响应不是合法 JSON，已降级离线回退。");
        }
        finally
        {
            owned?.Dispose();
        }
    }

    private AiAnswer ParseResponse(string text)
    {
        using var document = JsonDocument.Parse(text);
        var root = document.RootElement;
        string? content = null;
        if (root.TryGetProperty("choices", out var choices)
            && choices.ValueKind == JsonValueKind.Array
            && choices.GetArrayLength() > 0
            && choices[0].TryGetProperty("message", out var message)
            && message.TryGetProperty("content", out var contentElement)
            && contentElement.ValueKind == JsonValueKind.String)
        {
            content = contentElement.GetString();
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return Degrade($"Provider「{Id}」响应缺少 choices[0].message.content，已降级离线回退。");
        }

        var model = root.TryGetProperty("model", out var modelElement) && modelElement.ValueKind == JsonValueKind.String
            ? modelElement.GetString()
            : null;
        return new AiAnswer(content.Trim(), FromAi: true, Model: string.IsNullOrWhiteSpace(model) ? _model : model);
    }

    private AiAnswer Degrade(string message) => new(message, FromAi: false, Model: _model, ErrorCode: LogEvents.AiProviderDegraded);

    private static string Snippet(string text)
    {
        var trimmed = text.Trim();
        return trimmed.Length <= ErrorSnippetChars ? trimmed : trimmed[..ErrorSnippetChars] + "…";
    }

    private sealed record ChatMessage(string Role, string Content);

    private sealed record ChatRequest(
        string Model,
        ChatMessage[] Messages,
        [property: JsonPropertyName("max_tokens")] int MaxTokens,
        bool Stream);
}

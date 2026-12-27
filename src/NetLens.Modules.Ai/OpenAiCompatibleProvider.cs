namespace NetLens.Modules.Ai;

using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>
/// OpenAI 兼容 Provider（M13）：向 <c>{BaseUrl}/chat/completions</c> 发送单轮对话请求并解析 <c>choices[0].message.content</c>；
/// 同时实现 <see cref="IStreamingAiEngine"/>（<c>stream: true</c> + SSE，逐条 <c>choices[0].delta.content</c>）。
/// 仅在用户配置并主动提问 / 测试时联网；失败不抛异常，而是返回 <see cref="AiAnswer.FromAi"/> 为 <c>false</c> 且带
/// <c>AI-2001</c> 的回答，由上层路由器统一降级离线；不记录提示词与 API Key。
/// </summary>
public sealed class OpenAiCompatibleProvider : IStreamingAiEngine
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

    /// <inheritdoc />
    public async IAsyncEnumerable<AiAnswerChunk> AskStreamingAsync(AiQuestion question, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        var start = await OpenStreamAsync(question, ct).ConfigureAwait(false);
        try
        {
            if (start.Response is null)
            {
                yield return new AiAnswerChunk(start.Error ?? "Provider 请求失败，已降级离线回退。", IsFinal: true, ErrorCode: LogEvents.AiProviderDegraded, Model: _model);
                yield break;
            }

            using var response = start.Response;
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                yield return new AiAnswerChunk(
                    $"Provider「{Id}」返回 HTTP {(int)response.StatusCode}：{Snippet(body)}",
                    IsFinal: true,
                    ErrorCode: LogEvents.AiProviderDegraded,
                    Model: _model);
                yield break;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            string? model = null;
            while (true)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null)
                {
                    break;
                }

                if (!line.StartsWith("data:", StringComparison.Ordinal))
                {
                    continue;
                }

                var payload = line["data:".Length..].Trim();
                if (payload.Length == 0)
                {
                    continue;
                }

                if (payload == "[DONE]")
                {
                    break;
                }

                string? delta = null;
                try
                {
                    using var document = JsonDocument.Parse(payload);
                    var root = document.RootElement;
                    if (root.TryGetProperty("model", out var modelElement) && modelElement.ValueKind == JsonValueKind.String)
                    {
                        model = modelElement.GetString();
                    }

                    if (root.TryGetProperty("choices", out var choices)
                        && choices.ValueKind == JsonValueKind.Array
                        && choices.GetArrayLength() > 0
                        && choices[0].TryGetProperty("delta", out var deltaElement)
                        && deltaElement.TryGetProperty("content", out var contentElement)
                        && contentElement.ValueKind == JsonValueKind.String)
                    {
                        delta = contentElement.GetString();
                    }
                }
                catch (JsonException)
                {
                    // ponytail: 单条事件坏掉就跳过，整段流仍可用；若上游长期发送非 JSON 事件，升级点是累计失败次数后整体降级。
                    continue;
                }

                if (!string.IsNullOrEmpty(delta))
                {
                    yield return new AiAnswerChunk(delta, Model: model ?? _model);
                }
            }

            yield return new AiAnswerChunk(string.Empty, IsFinal: true, Model: model ?? _model);
        }
        finally
        {
            start.Owned?.Dispose();
        }
    }

    private async Task<StreamStart> OpenStreamAsync(AiQuestion question, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(
            new ChatRequest(
                _model,
                [new ChatMessage("user", question.Prompt ?? string.Empty)],
                question.MaxTokens,
                Stream: true),
            JsonOptions);
        var owned = _httpClient is null ? new HttpClient { Timeout = _timeout } : null;
        var client = _httpClient ?? owned!;
        try
        {
            var request = new HttpRequestMessage(HttpMethod.Post, Endpoint)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            if (_apiKey is not null)
            {
                request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + _apiKey);
            }

            var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return new StreamStart(response, null, owned);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            owned?.Dispose();
            throw;
        }
        catch (OperationCanceledException)
        {
            owned?.Dispose();
            return new StreamStart(null, $"Provider「{Id}」请求超时（{_timeout.TotalSeconds:F0} 秒），已降级离线回退。", null);
        }
        catch (HttpRequestException ex)
        {
            owned?.Dispose();
            return new StreamStart(null, $"Provider「{Id}」网络错误：{ex.Message}", null);
        }
    }

    private sealed record StreamStart(HttpResponseMessage? Response, string? Error, HttpClient? Owned);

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
        var (promptTokens, completionTokens) = Usage(root);
        return new AiAnswer(
            content.Trim(),
            FromAi: true,
            Model: string.IsNullOrWhiteSpace(model) ? _model : model,
            PromptTokens: promptTokens,
            CompletionTokens: completionTokens);
    }

    /// <summary>读 <c>usage.prompt_tokens</c> / <c>usage.completion_tokens</c>（缺失或非数字按 0，用于成本统计）。</summary>
    private static (int Prompt, int Completion) Usage(JsonElement root)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return (0, 0);
        }

        static int Read(JsonElement element, string name) =>
            element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number)
                ? Math.Max(0, number)
                : 0;

        return (Read(usage, "prompt_tokens"), Read(usage, "completion_tokens"));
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

namespace NetLens.Kernel.Contracts;

using System.Text.Json;

/// <summary>AI 追问（M13）：只带用户问题与可选上下文引用（会话/流 Id），不携带载荷原文。</summary>
/// <param name="Prompt">用户问题（已脱敏的纯文本）。</param>
/// <param name="ContextRefs">上下文引用（如流 Id、包 Id；由 Provider 按需自行取数）。</param>
/// <param name="MaxTokens">输出长度上限。</param>
public sealed record AiQuestion(string Prompt, IReadOnlyList<string>? ContextRefs = null, int MaxTokens = 512);

/// <summary>AI 回答；<see cref="FromAi"/> 为 <c>false</c> 表示来自离线回退而不是模型。</summary>
/// <param name="Text">回答文本（保留原文，不做二次加工）。</param>
/// <param name="FromAi">是否由模型生成。</param>
/// <param name="Model">模型标识（可空）。</param>
/// <param name="ErrorCode">降级/失败事件码（可空，如 <c>AI-2001</c>）。</param>
/// <param name="PromptTokens">Prompt token 数（Provider 未下发 <c>usage</c> 时为 0）。</param>
/// <param name="CompletionTokens">补全 token 数（同上）。</param>
public sealed record AiAnswer(
    string Text,
    bool FromAi,
    string? Model = null,
    string? ErrorCode = null,
    int PromptTokens = 0,
    int CompletionTokens = 0);

/// <summary>AI 引擎契约（M13）：远程 Provider、离线回退与测试桩都实现它，调用方只依赖本契约。</summary>
public interface IAiEngine
{
    /// <summary>提问并等回答；实现方负责超时、鉴权与降级。</summary>
    /// <param name="question">提问。</param>
    /// <param name="ct">取消令牌。</param>
    Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct);
}

/// <summary>流式回答分片（M13 / SSE）：<see cref="IsFinal"/> 为 <c>true</c> 表示本次流结束。</summary>
/// <param name="Text">增量文本（收尾分片可空）。</param>
/// <param name="IsFinal">是否为最后一个分片。</param>
/// <param name="ErrorCode">降级 / 失败码（可空，如 <c>AI-2001</c>）。</param>
/// <param name="Model">模型标识（可空）。</param>
public sealed record AiAnswerChunk(string Text, bool IsFinal = false, string? ErrorCode = null, string? Model = null);

/// <summary>流式 AI 引擎契约（M13）：SSE 增量输出；失败以降级码结束流，不抛异常（取消除外）。</summary>
public interface IStreamingAiEngine : IAiEngine
{
    /// <summary>流式提问。</summary>
    /// <param name="question">提问。</param>
    /// <param name="ct">取消令牌。</param>
    IAsyncEnumerable<AiAnswerChunk> AskStreamingAsync(AiQuestion question, CancellationToken ct);
}

/// <summary>AI 工具契约（M13）：模型可调用的只读查询，入参与结果都是 JSON；写操作不通过本接口。</summary>
public interface IAiTool
{
    /// <summary>工具名（模型调用时使用，稳定标识）。</summary>
    string Name { get; }

    /// <summary>工具说明（给模型看的能力描述）。</summary>
    string Description { get; }

    /// <summary>是否为写操作工具（写操作必须经调用方确认，本接口不直接执行写）。</summary>
    bool IsMutating => false;

    /// <summary>执行工具；只读，不得改包、不得发网络请求。</summary>
    /// <param name="arguments">入参 JSON。</param>
    /// <param name="ct">取消令牌。</param>
    ValueTask<JsonElement> InvokeAsync(JsonElement arguments, CancellationToken ct);
}

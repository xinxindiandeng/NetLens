namespace NetLens.Kernel.Models;

using System.Text.Json;
using NetLens.Kernel.Contracts;

/// <summary>AI 隐私模式（M13）：默认只把脱敏后的摘要交给远程 Provider。</summary>
public enum AiPrivacyMode
{
    /// <summary>脱敏后上云（默认；不发送原文载荷与凭据）。</summary>
    RedactedCloud,

    /// <summary>仅本地：不调用远程 Provider。</summary>
    LocalOnly,
}

/// <summary>单次 AI 运行选项（M13）：Provider / 模型 / 隐私 / 超时。</summary>
/// <param name="ProviderId">指定 Provider 标识（可空，用当前活动 Provider）。</param>
/// <param name="Model">指定模型名（可空，用 Provider 默认模型）。</param>
/// <param name="Privacy">隐私模式（默认脱敏上云）。</param>
/// <param name="IncludePayloadHex">是否附带脱敏后的载荷预览。</param>
/// <param name="Timeout">本次运行超时（可空，用引擎默认）。</param>
/// <param name="OfflineOnly">只走离线路径，不请求远程模型。</param>
public sealed record AiRunOptions(
    string? ProviderId = null,
    string? Model = null,
    AiPrivacyMode Privacy = AiPrivacyMode.RedactedCloud,
    bool IncludePayloadHex = false,
    TimeSpan? Timeout = null,
    bool OfflineOnly = false);

/// <summary>AI 上下文范围种类（M13）。</summary>
public enum AiScopeKind
{
    /// <summary>选中包。</summary>
    SelectedPackets,

    /// <summary>某条流内的包。</summary>
    PacketsOfFlow,

    /// <summary>单个 HTTP 事务。</summary>
    Exchange,

    /// <summary>单条流。</summary>
    Flow,

    /// <summary>整个会话。</summary>
    Session,

    /// <summary>过滤结果。</summary>
    FilterResult,

    /// <summary>自定义组合。</summary>
    Custom,
}

/// <summary>AI 上下文范围参数（M13）。不含任何载荷原文。</summary>
/// <param name="Kind">范围种类。</param>
/// <param name="PacketIds">包 Id 列表（可空）。</param>
/// <param name="ExchangeIds">事务 Id 列表（可空）。</param>
/// <param name="FlowIds">流 Id 列表（可空）。</param>
/// <param name="FilterExpression">过滤表达式（仅 <see cref="AiScopeKind.FilterResult"/> 使用）。</param>
/// <param name="MaxPackets">最多参与摘要的包数。</param>
/// <param name="MaxBytes">最多参与摘要的字节数。</param>
public sealed record AiContextScope(
    AiScopeKind Kind,
    IReadOnlyList<long>? PacketIds = null,
    IReadOnlyList<long>? ExchangeIds = null,
    IReadOnlyList<long>? FlowIds = null,
    string? FilterExpression = null,
    int MaxPackets = 50,
    int MaxBytes = 65536);

/// <summary>AI 提问请求（M13 服务层统一入参）。</summary>
/// <param name="Prompt">用户问题（服务层先脱敏）。</param>
/// <param name="ContextRefs">上下文引用（如 <c>packet:12</c>、<c>flow:3</c>）。</param>
/// <param name="MaxTokens">输出长度上限。</param>
/// <param name="ConversationId">会话 Id（可空；提供时追加到对话历史）。</param>
/// <param name="Run">运行选项（可空）。</param>
public sealed record AiPromptRequest(
    string Prompt,
    IReadOnlyList<string>? ContextRefs = null,
    int MaxTokens = 512,
    Guid? ConversationId = null,
    AiRunOptions? Run = null);

/// <summary>AI 流式事件类型。</summary>
public enum AiStreamEventKind
{
    /// <summary>回答文本增量（当前非流式引擎一次性给出全文）。</summary>
    Delta,

    /// <summary>模型请求调用工具。</summary>
    ToolCall,

    /// <summary>工具调用结果。</summary>
    ToolResult,

    /// <summary>回答结束。</summary>
    Done,

    /// <summary>降级 / 失败提示（不携带模型原文）。</summary>
    Error,
}

/// <summary>AI 流式事件（M13 服务层 <c>AskAsync</c> 产出）。</summary>
/// <param name="Kind">事件类型。</param>
/// <param name="Text">文本内容（可空）。</param>
/// <param name="ToolName">工具名（仅工具事件）。</param>
/// <param name="ErrorCode">降级 / 失败事件码（可空，如 <c>AI-2001</c>）。</param>
public sealed record AiStreamEvent(
    AiStreamEventKind Kind,
    string? Text = null,
    string? ToolName = null,
    string? ErrorCode = null);

/// <summary>包解释结果（M13 服务层）。</summary>
/// <param name="PacketId">包 Id。</param>
/// <param name="Summary">回答全文（失败时为离线回退文本）。</param>
/// <param name="Experts">该包现有专家提示。</param>
/// <param name="Answer">底层回答（含来源与降级码）。</param>
public sealed record PacketExplanation(
    long PacketId,
    string Summary,
    IReadOnlyList<ExpertInfo> Experts,
    AiAnswer Answer);

/// <summary>会改动状态的工具调用请求（M13）：执行前必须经调用方确认。</summary>
/// <param name="ToolName">工具名。</param>
/// <param name="Arguments">入参 JSON。</param>
/// <param name="RequiresConfirmation">是否要求确认（恒为 true）。</param>
public sealed record MutatingToolRequest(
    string ToolName,
    JsonElement Arguments,
    bool RequiresConfirmation = true);

/// <summary>AI 工具调用结果（M13 服务层）。</summary>
/// <param name="IsSuccess">是否成功返回结果。</param>
/// <param name="ToolName">工具名。</param>
/// <param name="OutputJson">工具输出 JSON 原文（失败可空）。</param>
/// <param name="ErrorCode">失败码（可空）。</param>
/// <param name="Error">失败原因（可空）。</param>
public sealed record AiToolResult(
    bool IsSuccess,
    string ToolName,
    string? OutputJson = null,
    string? ErrorCode = null,
    string? Error = null);

/// <summary>对话消息（M13 对话历史）。</summary>
/// <param name="Role">角色（<c>user</c> / <c>assistant</c> / <c>system</c>）。</param>
/// <param name="Text">消息文本（已脱敏）。</param>
/// <param name="At">时间。</param>
public sealed record AiMessage(string Role, string Text, DateTimeOffset At);

/// <summary>一次 AI 对话（M13 对话历史）。</summary>
/// <param name="Id">对话 Id。</param>
/// <param name="SessionId">关联抓包会话 Id（可空）。</param>
/// <param name="Title">标题（取首个问题前若干字符）。</param>
/// <param name="Messages">消息列表。</param>
/// <param name="UpdatedAt">最后更新时间。</param>
public sealed record AiConversation(
    Guid Id,
    long? SessionId,
    string Title,
    IReadOnlyList<AiMessage> Messages,
    DateTimeOffset UpdatedAt);

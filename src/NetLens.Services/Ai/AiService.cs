namespace NetLens.Services.Ai;

using System.Runtime.CompilerServices;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Ai;

/// <summary>
/// AI 服务门面（M13 / §5）：编排问答（流式事件包装）、解释包、诊断流、过滤建议、工具调用与确认、
/// Provider 连接测试与对话历史。只做参数校验、脱敏、超时控制与对话记录；
/// 远程调用与降级一律经 <see cref="AssistantEngine"/>（未配置 / 失败回退离线并标 <c>AI-2001</c>）。
/// </summary>
public sealed class AiService
{
    private const int TitleMaxChars = 24;

    private readonly AssistantEngine _assistant;
    private readonly AiProviderSettingsService? _providers;
    private readonly AiToolRegistry? _tools;
    private readonly AiConversationStore _conversations;
    private readonly ISessionStore? _sessions;
    private readonly Func<long, FlowSnapshot?>? _flowLookup;
    private readonly IClock _clock;

    /// <summary>构造 AI 服务门面。</summary>
    /// <param name="assistant">助手引擎（必需）。</param>
    /// <param name="providers">Provider 设置服务（可空；仅连接测试使用）。</param>
    /// <param name="tools">AI 工具注册表（可空；工具调用需要）。</param>
    /// <param name="conversations">对话存储（可空，缺省内存存储）。</param>
    /// <param name="sessions">会话存储（可空；解释包需要）。</param>
    /// <param name="flowLookup">流快照解析委托（可空；诊断流需要）。</param>
    /// <param name="clock">时钟（可空，缺省系统时钟）。</param>
    public AiService(
        AssistantEngine assistant,
        AiProviderSettingsService? providers = null,
        AiToolRegistry? tools = null,
        AiConversationStore? conversations = null,
        ISessionStore? sessions = null,
        Func<long, FlowSnapshot?>? flowLookup = null,
        IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        _assistant = assistant;
        _providers = providers;
        _tools = tools;
        _conversations = conversations ?? new AiConversationStore();
        _sessions = sessions;
        _flowLookup = flowLookup;
        _clock = clock ?? SystemClock.Instance;
    }

    /// <summary>对话历史存储。</summary>
    public AiConversationStore Conversations => _conversations;

    /// <summary>
    /// 提问并以流式事件返回（当前引擎非流式：先给一个 <see cref="AiStreamEventKind.Delta"/> 全文，
    /// 失败降级时追加 <see cref="AiStreamEventKind.Error"/>，最后 <see cref="AiStreamEventKind.Done"/>）；
    /// 回答与问题（均已脱敏）会记录到对话历史。
    /// </summary>
    /// <param name="request">提问请求。</param>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<AiStreamEvent> AskAsync(
        AiPromptRequest request,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (string.IsNullOrWhiteSpace(request.Prompt))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_prompt", "提问内容不能为空。"));
        }

        var redacted = RedactionPipeline.Redact(request.Prompt);
        using var timeout = CreateTimeoutSource(request.Run?.Timeout, ct);
        var answer = await _assistant.AskAsync(redacted, request.ContextRefs, timeout?.Token ?? ct).ConfigureAwait(false);
        await AppendConversationAsync(request.ConversationId, redacted, answer.Text, ct).ConfigureAwait(false);

        yield return new AiStreamEvent(AiStreamEventKind.Delta, Text: answer.Text);
        if (!answer.FromAi && answer.ErrorCode is not null)
        {
            yield return new AiStreamEvent(AiStreamEventKind.Error, Text: answer.Text, ErrorCode: answer.ErrorCode);
        }

        yield return new AiStreamEvent(AiStreamEventKind.Done);
    }

    /// <summary>
    /// 解释一个数据包：取包记录后交助手引擎组织提示词；<paramref name="options"/> 指定
    /// <see cref="AiRunOptions.OfflineOnly"/> 时只产出确定性的包摘要（不请求模型）。
    /// </summary>
    /// <param name="packetId">包 Id。</param>
    /// <param name="options">运行选项（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<PacketExplanation> ExplainPacketAsync(
        long packetId,
        AiRunOptions? options = null,
        CancellationToken ct = default)
    {
        if (packetId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_packet", "包 Id 必须大于 0。"));
        }

        if (_sessions is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "ai.sessions_unavailable", "会话存储未接入，无法读取数据包。"));
        }

        var packet = await _sessions.GetPacketAsync(packetId, ct).ConfigureAwait(false)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "ai.packet_not_found", $"未找到数据包 #{packetId}。"));

        if (options?.OfflineOnly == true)
        {
            var offline = BuildOfflineExplanation(packet);
            var offlineAnswer = new AiAnswer(offline, FromAi: false);
            return new PacketExplanation(packetId, offline, [.. packet.Experts], offlineAnswer);
        }

        using var timeout = CreateTimeoutSource(options?.Timeout, ct);
        var answer = await _assistant.ExplainPacketAsync(packet, timeout?.Token ?? ct).ConfigureAwait(false);
        return new PacketExplanation(packetId, answer.Text, [.. packet.Experts], answer);
    }

    /// <summary>
    /// 诊断一条流：始终返回离线启发式结论，模型回答作为补充（不可用时回答带 <c>AI-2001</c>）。
    /// 流快照由构造时注入的解析委托提供。
    /// </summary>
    /// <param name="scope">上下文范围（需包含至少一条流 Id）。</param>
    /// <param name="options">运行选项（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AssistantDiagnosis> DiagnoseAsync(
        AiContextScope scope,
        AiRunOptions? options = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(scope);
        var flowId = scope.FlowIds is { Count: > 0 } ? scope.FlowIds[0] : 0;
        if (flowId <= 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_scope", "诊断范围需要至少一条流 Id。"));
        }

        var flow = _flowLookup?.Invoke(flowId)
            ?? throw new NetLensException(new ErrorInfo(ErrorKind.NotFound, "ai.flow_not_found", $"未找到流 #{flowId}。"));
        using var timeout = CreateTimeoutSource(options?.Timeout, ct);
        return await _assistant.DiagnoseAsync(flow, experts: null, exchanges: null, ct: timeout?.Token ?? ct).ConfigureAwait(false);
    }

    /// <summary>把自然语言描述转换为显示过滤器建议（确定性映射始终可用）。</summary>
    /// <param name="naturalLanguage">自然语言筛选需求。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<FilterSuggestion> GenerateFilterAsync(string naturalLanguage, CancellationToken ct = default) =>
        _assistant.GenerateFilterAsync(naturalLanguage, ct);

    /// <summary>
    /// 调用一个已登记的 AI 工具：写操作工具（<see cref="IAiTool.IsMutating"/>）必须先经
    /// <paramref name="confirm"/> 确认；未确认返回 <c>ai.tool_declined</c>，不执行工具。
    /// </summary>
    /// <param name="tool">工具名。</param>
    /// <param name="arguments">入参 JSON。</param>
    /// <param name="confirm">写操作确认回调（只读工具不调用）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AiToolResult> InvokeToolAsync(
        string tool,
        JsonElement arguments,
        Func<MutatingToolRequest, Task<bool>>? confirm = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(tool))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.tool_not_found", "工具名不能为空。"));
        }

        if (_tools is null || !_tools.TryGet(tool, out var implementation))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.tool_not_found", $"AI 工具「{tool}」未登记。"));
        }

        if (implementation.IsMutating)
        {
            if (confirm is null)
            {
                return new AiToolResult(false, implementation.Name, ErrorCode: "ai.tool_declined", Error: "写操作工具需要用户确认。");
            }

            var approved = await confirm(new MutatingToolRequest(implementation.Name, arguments)).ConfigureAwait(false);
            if (!approved)
            {
                return new AiToolResult(false, implementation.Name, ErrorCode: "ai.tool_declined", Error: "用户未确认，已取消工具调用。");
            }
        }

        try
        {
            var output = await implementation.InvokeAsync(arguments, ct).ConfigureAwait(false);
            return new AiToolResult(true, implementation.Name, OutputJson: output.GetRawText());
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (NetLensException ex)
        {
            return new AiToolResult(false, implementation.Name, ErrorCode: ex.Error.Code, Error: ex.Error.Message);
        }
        catch (JsonException ex)
        {
            return new AiToolResult(false, implementation.Name, ErrorCode: "ai.tool_invalid_arguments", Error: ex.Message);
        }
    }

    /// <summary>测试指定 Provider 的连接（不返回 Key）。未接入 Provider 设置服务时返回 <c>Unsupported</c>。</summary>
    /// <param name="providerId">Provider 标识。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AiProviderTestResult> TestProviderAsync(string providerId, CancellationToken ct = default)
    {
        if (_providers is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Unsupported, "ai.providers_unavailable", "AI Provider 设置服务未接入。"));
        }

        if (string.IsNullOrWhiteSpace(providerId))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.unknown_provider", "Provider 标识不能为空。"));
        }

        return _providers.TestAsync(providerId.Trim(), "请回复 OK，用于测试连接。", ct);
    }

    /// <summary>列出对话历史（可按抓包会话过滤）。</summary>
    /// <param name="sessionId">抓包会话 Id（可空）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<IReadOnlyList<AiConversation>> ListConversationsAsync(long? sessionId = null, CancellationToken ct = default) =>
        _conversations.ListAsync(sessionId, ct);

    /// <summary>删除一次对话。</summary>
    /// <param name="conversationId">对话 Id。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<bool> DeleteConversationAsync(Guid conversationId, CancellationToken ct = default) =>
        _conversations.DeleteAsync(conversationId, ct);

    private async Task AppendConversationAsync(Guid? conversationId, string prompt, string answer, CancellationToken ct)
    {
        var id = conversationId ?? Guid.NewGuid();
        var existing = await _conversations.GetAsync(id, ct).ConfigureAwait(false);
        var now = _clock.UtcNow;
        var title = existing?.Title;
        if (string.IsNullOrWhiteSpace(title))
        {
            var trimmed = prompt.Trim();
            title = trimmed.Length <= TitleMaxChars ? trimmed : trimmed[..(TitleMaxChars - 1)] + "…";
        }

        var messages = existing is null ? new List<AiMessage>() : [.. existing.Messages];
        messages.Add(new AiMessage("user", prompt, now));
        messages.Add(new AiMessage("assistant", answer, now));
        await _conversations.SaveAsync(
            new AiConversation(id, existing?.SessionId, title, messages, now),
            ct).ConfigureAwait(false);
    }

    private static CancellationTokenSource? CreateTimeoutSource(TimeSpan? timeout, CancellationToken ct)
    {
        if (timeout is not { } value || value <= TimeSpan.Zero)
        {
            return null;
        }

        var source = CancellationTokenSource.CreateLinkedTokenSource(ct);
        source.CancelAfter(value);
        return source;
    }

    private static string BuildOfflineExplanation(PacketRecord packet)
    {
        var lines = new List<string>
        {
            $"离线摘要：包 #{packet.Id}（会话 {packet.SessionId}，序号 {packet.Sequence}）。",
            $"方向 {packet.Direction}，顶层协议 {packet.TopProtocol}，应用层协议 {packet.AppProtocol}，判定 {packet.Verdict}。",
            $"长度：捕获 {packet.CapturedLength} 字节 / 原始 {packet.OriginalLength} 字节。",
            packet.Experts.Count > 0
                ? $"专家提示 {packet.Experts.Count} 条：" + string.Join("；", packet.Experts.Select(item => $"[{item.Severity}] {item.Summary}"))
                : "专家提示：无。",
        };
        return string.Join("\n", lines);
    }
}

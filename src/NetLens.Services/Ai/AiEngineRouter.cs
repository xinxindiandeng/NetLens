namespace NetLens.Services.Ai;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>
/// AI 引擎路由器（M13 骨架）：优先用远程 Provider，未配置或调用失败时回退到离线引擎，并如实标注来源与降级码。
/// 本层不联网、不拼提示词、不做脱敏（Provider 实现负责），只做选择与降级。
/// </summary>
public sealed class AiEngineRouter : IAiEngine
{
    private readonly IAiEngine? _provider;
    private readonly IAiEngine _offline;
    private readonly Action<string>? _warn;

    /// <summary>构造路由器。</summary>
    /// <param name="provider">远程 Provider（可空 = 未配置，直接走离线）。</param>
    /// <param name="offline">离线回退引擎（可空 = 默认 <see cref="OfflineAiEngine"/>）。</param>
    /// <param name="warn">降级原因回调（可空，通常接日志 `AI-2001`）。</param>
    public AiEngineRouter(IAiEngine? provider, IAiEngine? offline = null, Action<string>? warn = null)
    {
        _provider = provider;
        _offline = offline ?? OfflineAiEngine.Instance;
        _warn = warn;
    }

    /// <summary>按注册表解析 Provider 后构造路由器。</summary>
    /// <param name="registry">Provider 注册表。</param>
    /// <param name="providerId">要使用的 Provider 标识（可空 = 未配置，直接走离线；未登记同样降级）。</param>
    /// <param name="offline">离线回退引擎（可空 = 默认 <see cref="OfflineAiEngine"/>）。</param>
    /// <param name="warn">降级原因回调（可空，通常接日志 `AI-2001`）。</param>
    public AiEngineRouter(AiProviderRegistry registry, string? providerId = null, IAiEngine? offline = null, Action<string>? warn = null)
        : this(provider: null, offline, warn)
    {
        ArgumentNullException.ThrowIfNull(registry);
        if (providerId is not null && registry.TryGet(providerId, out var engine))
        {
            _provider = engine;
            return;
        }

        warn?.Invoke(providerId is null
            ? "未配置 AI Provider，已走离线回退。"
            : $"AI Provider「{providerId}」未登记，已降级离线回退。");
    }

    /// <summary>是否已配置远程 Provider。</summary>
    public bool HasProvider => _provider is not null;

    /// <inheritdoc />
    public async Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        if (_provider is null)
        {
            return await _offline.AskAsync(question, ct).ConfigureAwait(false);
        }

        try
        {
            var answer = await _provider.AskAsync(question, ct).ConfigureAwait(false);
            // Provider 自己声明不是模型输出（如内部降级）时补上统一降级码，调用方只需看 FromAi。
            return answer.FromAi ? answer : answer with { ErrorCode = answer.ErrorCode ?? LogEvents.AiProviderDegraded };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _warn?.Invoke($"AI Provider 不可用（{ex.GetType().Name}），已降级离线回退。");
            var fallback = await _offline.AskAsync(question, ct).ConfigureAwait(false);
            return fallback with { ErrorCode = LogEvents.AiProviderDegraded };
        }
    }
}

/// <summary>
/// 离线回退引擎：不做任何推断，只明确告知「未配置 AI」，避免把占位文案伪装成模型结论。
/// 确定性的抓包诊断请走 <see cref="HeuristicDiagnosisEngine"/>。
/// </summary>
public sealed class OfflineAiEngine : IAiEngine
{
    /// <summary>共享实例（无状态）。</summary>
    public static OfflineAiEngine Instance { get; } = new();

    private const string Message = "当前未配置 AI Provider，无法生成自然语言结论；可先看抓包诊断页的离线结论，或配置 Provider 后重试。";

    /// <inheritdoc />
    public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new AiAnswer(Message, FromAi: false, Model: null, ErrorCode: LogEvents.AiProviderDegraded));
    }
}

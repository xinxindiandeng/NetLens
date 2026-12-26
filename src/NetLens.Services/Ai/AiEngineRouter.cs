namespace NetLens.Services.Ai;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Modules.Ai;

/// <summary>
/// AI 引擎路由器（M13）：优先用远程 Provider，未配置、调用失败或断路器打开时回退到离线引擎，并如实标注来源与降级码。
/// 本层不联网、不拼提示词、不做脱敏（Provider 实现负责），只做选择、断路器与降级。
/// </summary>
public sealed class AiEngineRouter : IAiEngine
{
    private readonly IAiEngine? _provider;
    private readonly IAiEngine _offline;
    private readonly Action<string>? _warn;
    private readonly AiCircuitBreaker? _breaker;
    private readonly string? _providerKey;

    /// <summary>构造路由器。</summary>
    /// <param name="provider">远程 Provider（可空 = 未配置，直接走离线）。</param>
    /// <param name="offline">离线回退引擎（可空 = 默认 <see cref="OfflineAiEngine"/>）。</param>
    /// <param name="warn">降级原因回调（可空，通常接日志 `AI-2001`）。</param>
    /// <param name="breaker">Provider 断路器（可空 = 不做熔断）。</param>
    /// <param name="providerKey">断路器使用的 Provider 键（可空 = 不记录断路器状态）。</param>
    public AiEngineRouter(
        IAiEngine? provider,
        IAiEngine? offline = null,
        Action<string>? warn = null,
        AiCircuitBreaker? breaker = null,
        string? providerKey = null)
    {
        _provider = provider;
        _offline = offline ?? OfflineAiEngine.Instance;
        _warn = warn;
        _breaker = breaker;
        _providerKey = providerKey;
    }

    /// <summary>按注册表解析 Provider 后构造路由器。</summary>
    /// <param name="registry">Provider 注册表。</param>
    /// <param name="providerId">要使用的 Provider 标识（可空 = 未配置，直接走离线；未登记同样降级）。</param>
    /// <param name="offline">离线回退引擎（可空 = 默认 <see cref="OfflineAiEngine"/>）。</param>
    /// <param name="warn">降级原因回调（可空，通常接日志 `AI-2001`）。</param>
    /// <param name="breaker">Provider 断路器（可空 = 不做熔断）。</param>
    public AiEngineRouter(
        AiProviderRegistry registry,
        string? providerId = null,
        IAiEngine? offline = null,
        Action<string>? warn = null,
        AiCircuitBreaker? breaker = null)
        : this(provider: null, offline, warn, breaker, providerId)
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

        if (_breaker is not null && _breaker.IsOpen(_providerKey))
        {
            _warn?.Invoke($"AI Provider「{_providerKey}」断路器已打开，已降级离线回退。");
            var circuitFallback = await _offline.AskAsync(question, ct).ConfigureAwait(false);
            return circuitFallback with { ErrorCode = LogEvents.AiProviderDegraded };
        }

        try
        {
            var answer = await _provider.AskAsync(question, ct).ConfigureAwait(false);
            if (answer.FromAi)
            {
                _breaker?.RecordSuccess(_providerKey);
                return answer;
            }

            // Provider 自己声明不是模型输出（如内部降级）时补上统一降级码并计入断路器失败。
            _breaker?.RecordFailure(_providerKey);
            return answer with { ErrorCode = answer.ErrorCode ?? LogEvents.AiProviderDegraded };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _breaker?.RecordFailure(_providerKey);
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

namespace NetLens.Services.Ai;

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Ai;

/// <summary>单个 Provider 的持久化配置（M13）：不含 API Key（Key 只进 <see cref="ISecretStore"/>）。</summary>
/// <param name="Id">Provider 标识（内置目录之一）。</param>
/// <param name="BaseUrl">OpenAI 兼容根地址。</param>
/// <param name="Model">模型标识。</param>
/// <param name="Enabled">是否参与路由（当前全部登记，保留字段供后续启停）。</param>
public sealed record AiProviderConfig(string Id, string BaseUrl, string Model, bool Enabled = true);

/// <summary>AI Provider 设置快照：当前生效 Provider（空 = 走离线回退）与各 Provider 配置。</summary>
/// <param name="ActiveProviderId">当前生效 Provider 标识（可空）。</param>
/// <param name="Providers">全部 Provider 配置。</param>
public sealed record AiProviderSettings(string? ActiveProviderId, IReadOnlyList<AiProviderConfig> Providers);

/// <summary>Provider 列表展示行（UI 只读）：配置 + 是否已设 Key + 是否当前生效。</summary>
/// <param name="Id">标识。</param>
/// <param name="DisplayName">显示名。</param>
/// <param name="Description">说明。</param>
/// <param name="BaseUrl">根地址。</param>
/// <param name="Model">模型。</param>
/// <param name="RequiresApiKey">是否通常需要 Key（仅提示）。</param>
/// <param name="HasApiKey">是否已保存 Key（只回布尔）。</param>
/// <param name="IsActive">是否当前生效。</param>
/// <param name="IsEnabled">是否启用。</param>
public sealed record AiProviderSummary(
    string Id,
    string DisplayName,
    string Description,
    string BaseUrl,
    string Model,
    bool RequiresApiKey,
    bool HasApiKey,
    bool IsActive,
    bool IsEnabled);

/// <summary>Provider 测试连接结果（不携带 Key）。</summary>
/// <param name="Ok">是否由模型生成（<c>false</c> 表示已降级离线或失败）。</param>
/// <param name="Message">回答或失败原因（中文）。</param>
/// <param name="Model">模型标识（可空）。</param>
/// <param name="ErrorCode">错误/降级码（可空，通常 <c>AI-2001</c>）。</param>
/// <param name="ElapsedMs">耗时（毫秒）。</param>
public sealed record AiProviderTestResult(
    bool Ok,
    string Message,
    string? Model = null,
    string? ErrorCode = null,
    long ElapsedMs = 0);

/// <summary>
/// AI Provider 设置服务（M13）：持久化 <c>config/ai-providers.json</c>（仅地址 / 模型 / 当前选择，不含 Key），
/// API Key 只经 <see cref="ISecretStore"/> 读写且只回布尔；重建 <see cref="AiProviderRegistry"/> 时统一套
/// <see cref="RedactingAiEngine"/> 脱敏，调用失败或未配置一律经 <see cref="AiEngineRouter"/> 降级离线并记 <c>AI-2001</c>。
/// </summary>
public sealed class AiProviderSettingsService : IDisposable
{
    private const int MaxApiKeyLength = 4096;
    private const string Category = "AI";

    private static readonly JsonSerializerOptions FileJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly string _settingsPath;
    private readonly ISecretStore _secrets;
    private readonly ILogSink _log;
    private readonly IClock _clock;
    private readonly AiProviderRegistry _registry;
    private readonly Func<AiProviderConfig, string?, IAiEngine> _engineFactory;
    private readonly AiCircuitBreaker _breaker;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private AiProviderSettings _current = Defaults();
    private bool _loaded;

    /// <summary>构造设置服务。</summary>
    /// <param name="settingsPath">设置文件路径（<c>config/ai-providers.json</c>）。</param>
    /// <param name="secrets">凭据存储（API Key 只存这里）。</param>
    /// <param name="log">日志（降级写 <c>AI-2001</c>）。</param>
    /// <param name="clock">时钟。</param>
    /// <param name="registry">Provider 注册表（可空，新建）。</param>
    /// <param name="engineFactory">引擎工厂（可空，默认 OpenAI 兼容 Provider + 脱敏装饰器；测试可注入桩）。</param>
    /// <param name="breaker">Provider 断路器（可空，新建：3 次 / 30 秒）。</param>
    public AiProviderSettingsService(
        string settingsPath,
        ISecretStore secrets,
        ILogSink log,
        IClock clock,
        AiProviderRegistry? registry = null,
        Func<AiProviderConfig, string?, IAiEngine>? engineFactory = null,
        AiCircuitBreaker? breaker = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        ArgumentNullException.ThrowIfNull(secrets);
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(clock);
        _settingsPath = settingsPath;
        _secrets = secrets;
        _log = log;
        _clock = clock;
        _registry = registry ?? new AiProviderRegistry();
        _engineFactory = engineFactory ?? ((config, apiKey) =>
            new RedactingAiEngine(new OpenAiCompatibleProvider(config.Id, config.BaseUrl, config.Model, apiKey)));
        _breaker = breaker ?? new AiCircuitBreaker(clock: clock);
    }

    /// <summary>释放内部信号量（进程退出或测试清理时调用）。</summary>
    public void Dispose() => _gate.Dispose();

    /// <summary>设置文件路径。</summary>
    public string SettingsPath => _settingsPath;

    /// <summary>Provider 注册表（按当前配置重建）。</summary>
    public AiProviderRegistry Registry => _registry;

    /// <summary>Provider 断路器（按 Provider 记录连续失败并在阈值后熔断）。</summary>
    public AiCircuitBreaker CircuitBreaker => _breaker;

    /// <summary>最近一次加载 / 保存后的设置快照。</summary>
    public AiProviderSettings Current => _current;

    /// <summary>API Key 在凭据存储中的键。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public static string SecretKey(string providerId) => "ai.provider." + (providerId ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>读取设置（文件缺失或损坏时回退默认配置，不覆盖原文件）并重建注册表。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<AiProviderSettings> LoadAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _current = ReadFile() ?? Defaults();
            _loaded = true;
            await RebuildRegistryAsync(ct).ConfigureAwait(false);
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>保存单个 Provider 配置（校验标识 / 地址 / 模型），落盘并重建注册表。</summary>
    /// <param name="config">Provider 配置。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AiProviderSettings> SaveProviderAsync(AiProviderConfig config, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(config);
        if (!AiProviderCatalog.TryGet(config.Id, out var definition))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.unknown_provider", $"未知 AI Provider「{config.Id}」。"));
        }

        var baseUrl = NormalizeBaseUrl(config.BaseUrl);
        var model = (config.Model ?? string.Empty).Trim();
        if (model.Length == 0)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_model", "模型标识不能为空。"));
        }

        var normalized = new AiProviderConfig(definition.Id, baseUrl, model, config.Enabled);
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureLoadedCoreAsync(ct).ConfigureAwait(false);
            var providers = _current.Providers
                .Select(item => string.Equals(item.Id, definition.Id, StringComparison.OrdinalIgnoreCase) ? normalized : item)
                .ToList();
            _current = new AiProviderSettings(_current.ActiveProviderId, providers);
            WriteFile(_current);
            await RebuildRegistryAsync(ct).ConfigureAwait(false);
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>设置当前生效 Provider（<c>null</c> 表示关闭 AI、全部走离线回退）。</summary>
    /// <param name="providerId">Provider 标识或 <c>null</c>。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AiProviderSettings> SetActiveAsync(string? providerId, CancellationToken ct = default)
    {
        string? active = null;
        if (!string.IsNullOrWhiteSpace(providerId))
        {
            if (!AiProviderCatalog.TryGet(providerId, out var definition))
            {
                throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.unknown_provider", $"未知 AI Provider「{providerId}」。"));
            }

            active = definition.Id;
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureLoadedCoreAsync(ct).ConfigureAwait(false);
            _current = new AiProviderSettings(active, _current.Providers);
            WriteFile(_current);
            return _current;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>保存或清除 API Key（空白 = 清除）；Key 只写凭据存储，不写设置文件。</summary>
    /// <param name="providerId">Provider 标识。</param>
    /// <param name="apiKey">API Key（可空或空白表示清除）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task SetApiKeyAsync(string providerId, string? apiKey, CancellationToken ct = default)
    {
        if (!AiProviderCatalog.TryGet(providerId, out var definition))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.unknown_provider", $"未知 AI Provider「{providerId}」。"));
        }

        var trimmed = (apiKey ?? string.Empty).Trim();
        if (trimmed.Length > MaxApiKeyLength)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_api_key", $"API Key 过长（上限 {MaxApiKeyLength} 字符）。"));
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureLoadedCoreAsync(ct).ConfigureAwait(false);
            if (trimmed.Length == 0)
            {
                await _secrets.DeleteAsync(SecretKey(definition.Id), ct).ConfigureAwait(false);
            }
            else
            {
                await _secrets.SetAsync(SecretKey(definition.Id), trimmed, ct).ConfigureAwait(false);
            }

            await RebuildRegistryAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>是否已为某 Provider 保存 Key（只回布尔）。</summary>
    /// <param name="providerId">Provider 标识。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<bool> HasApiKeyAsync(string providerId, CancellationToken ct = default)
    {
        var value = await _secrets.GetAsync(SecretKey(providerId), ct).ConfigureAwait(false);
        return !string.IsNullOrWhiteSpace(value);
    }

    /// <summary>读取全部 Provider 展示行（配置 + 是否已设 Key + 是否当前生效）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<AiProviderSummary>> GetSummariesAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureLoadedCoreAsync(ct).ConfigureAwait(false);
            var list = new List<AiProviderSummary>(AiProviderCatalog.All.Count);
            foreach (var definition in AiProviderCatalog.All)
            {
                var config = FindConfig(_current, definition);
                var hasKey = !string.IsNullOrWhiteSpace(await _secrets.GetAsync(SecretKey(definition.Id), ct).ConfigureAwait(false));
                list.Add(new AiProviderSummary(
                    definition.Id,
                    definition.DisplayName,
                    definition.Description,
                    config.BaseUrl,
                    config.Model,
                    definition.RequiresApiKey,
                    hasKey,
                    string.Equals(_current.ActiveProviderId, definition.Id, StringComparison.OrdinalIgnoreCase),
                    config.Enabled));
            }

            return list;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>指定 Provider 的断路器是否处于打开状态。</summary>
    /// <param name="providerId">Provider 标识。</param>
    public bool IsCircuitOpen(string providerId) => _breaker.IsOpen(providerId);

    /// <summary>手动重置断路器（用户排查后可立即重试）。</summary>
    /// <param name="providerId">Provider 标识（可空 = 全部重置）。</param>
    public void ResetCircuit(string? providerId = null) => _breaker.Reset(providerId);

    /// <summary>向当前生效 Provider 提问；未配置 / 失败 / 断路器打开时经路由器降级离线并记 <c>AI-2001</c>。</summary>
    /// <param name="prompt">问题文本（会先经 <see cref="PromptRedactor"/> 脱敏）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AiAnswer> AskAsync(string prompt, CancellationToken ct = default) =>
        AskAsync(new AiQuestion(prompt ?? string.Empty), ct);

    /// <summary>向当前生效 Provider 提问（保留上下文引用）；未配置 / 失败 / 断路器打开时降级离线并记 <c>AI-2001</c>。</summary>
    /// <param name="question">提问（含可选上下文引用）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        var warned = false;
        void Warn(string message)
        {
            warned = true;
            LogDegraded(message);
        }

        AiEngineRouter router;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureLoadedCoreAsync(ct).ConfigureAwait(false);
            router = new AiEngineRouter(_registry, _current.ActiveProviderId, OfflineAiEngine.Instance, Warn, _breaker);
        }
        finally
        {
            _gate.Release();
        }

        var answer = await router.AskAsync(question, ct).ConfigureAwait(false);
        if (!answer.FromAi && !warned)
        {
            LogDegraded("AI Provider 未生成回答，已降级离线回退。");
        }

        return answer;
    }

    /// <summary>
    /// 向当前生效 Provider 发起流式提问（SSE 增量）：未配置 / 断路器打开 / 内层不支持流式时退化，
    /// 并在首个（也是唯一）分片上带 <c>AI-2001</c>；流式路径不更新断路器计数（半途取消不应记失败）。
    /// </summary>
    /// <param name="question">提问（含可选上下文引用）。</param>
    /// <param name="ct">取消令牌。</param>
    public async IAsyncEnumerable<AiAnswerChunk> AskStreamingAsync(
        AiQuestion question,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(question);
        IAiEngine? provider = null;
        var warned = false;
        void Warn(string message)
        {
            warned = true;
            LogDegraded(message);
        }

        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureLoadedCoreAsync(ct).ConfigureAwait(false);
            var providerKey = _current.ActiveProviderId;
            if (providerKey is null)
            {
                Warn("未配置生效 AI Provider，已降级离线回退。");
            }
            else if (_breaker.IsOpen(providerKey))
            {
                Warn($"Provider「{providerKey}」已熔断，已降级离线回退。");
            }
            else if (!_registry.TryGet(providerKey, out provider))
            {
                Warn($"Provider「{providerKey}」未登记，已降级离线回退。");
            }
        }
        finally
        {
            _gate.Release();
        }

        if (provider is IStreamingAiEngine streaming)
        {
            await foreach (var chunk in streaming.AskStreamingAsync(question, ct).ConfigureAwait(false))
            {
                yield return chunk;
            }

            yield break;
        }

        var answer = provider is null
            ? new AiAnswer("AI Provider 未配置或不可用，已降级离线回退。", FromAi: false, ErrorCode: LogEvents.AiProviderDegraded)
            : await provider.AskAsync(question, ct).ConfigureAwait(false);
        if (!answer.FromAi && !warned)
        {
            LogDegraded("AI Provider 未生成回答，已降级离线回退。");
        }

        yield return new AiAnswerChunk(
            answer.Text,
            IsFinal: true,
            ErrorCode: answer.ErrorCode ?? (answer.FromAi ? null : LogEvents.AiProviderDegraded),
            Model: answer.Model);
    }

    /// <summary>测试指定 Provider（不影响当前生效选择）；返回耗时与回答 / 失败原因。</summary>
    /// <param name="providerId">Provider 标识。</param>
    /// <param name="prompt">测试问题。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AiProviderTestResult> TestAsync(string providerId, string prompt, CancellationToken ct = default)
    {
        if (!AiProviderCatalog.TryGet(providerId, out var definition))
        {
            return new AiProviderTestResult(false, $"未知 AI Provider「{providerId}」。", ErrorCode: "ai.unknown_provider");
        }

        var warned = false;
        void Warn(string message)
        {
            warned = true;
            LogDegraded(message);
        }

        AiEngineRouter router;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await EnsureLoadedCoreAsync(ct).ConfigureAwait(false);
            router = new AiEngineRouter(_registry, definition.Id, OfflineAiEngine.Instance, Warn, _breaker);
        }
        finally
        {
            _gate.Release();
        }

        var stopwatch = Stopwatch.StartNew();
        var answer = await router.AskAsync(new AiQuestion(prompt ?? string.Empty), ct).ConfigureAwait(false);
        stopwatch.Stop();
        if (!answer.FromAi && !warned)
        {
            LogDegraded($"AI Provider「{definition.Id}」测试未生成回答，已降级离线回退。");
        }

        return new AiProviderTestResult(answer.FromAi, answer.Text, answer.Model, answer.ErrorCode, stopwatch.ElapsedMilliseconds);
    }

    private static IReadOnlyList<AiProviderConfig> DefaultConfigs() =>
        [.. AiProviderCatalog.All.Select(item => new AiProviderConfig(item.Id, item.BaseUrl, item.DefaultModel))];

    private static AiProviderSettings Defaults() => new(null, DefaultConfigs());

    private static AiProviderConfig FindConfig(AiProviderSettings settings, AiProviderDefinition definition) =>
        settings.Providers.FirstOrDefault(item => string.Equals(item.Id, definition.Id, StringComparison.OrdinalIgnoreCase))
        ?? new AiProviderConfig(definition.Id, definition.BaseUrl, definition.DefaultModel);

    private static string NormalizeBaseUrl(string? baseUrl)
    {
        var trimmed = (baseUrl ?? string.Empty).Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "ai.invalid_base_url", "Provider 地址必须是 http 或 https 的绝对 URL。"));
        }

        return trimmed.TrimEnd('/');
    }

    private async Task EnsureLoadedCoreAsync(CancellationToken ct)
    {
        if (_loaded)
        {
            return;
        }

        _current = ReadFile() ?? Defaults();
        _loaded = true;
        await RebuildRegistryAsync(ct).ConfigureAwait(false);
    }

    private async Task RebuildRegistryAsync(CancellationToken ct)
    {
        foreach (var definition in AiProviderCatalog.All)
        {
            var config = FindConfig(_current, definition);
            var apiKey = await _secrets.GetAsync(SecretKey(definition.Id), ct).ConfigureAwait(false);
            _registry.RegisterOrReplace(definition.Id, _engineFactory(config, apiKey));
        }
    }

    private AiProviderSettings? ReadFile()
    {
        if (!File.Exists(_settingsPath))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
            var stored = JsonSerializer.Deserialize<StoredSettings>(json, FileJsonOptions);
            if (stored is null)
            {
                return null;
            }

            var providers = new List<AiProviderConfig>();
            foreach (var definition in AiProviderCatalog.All)
            {
                var saved = stored.Providers?.FirstOrDefault(item =>
                    item is not null && string.Equals(item.Id?.Trim(), definition.Id, StringComparison.OrdinalIgnoreCase));
                var baseUrl = string.IsNullOrWhiteSpace(saved?.BaseUrl) ? definition.BaseUrl : saved!.BaseUrl!.Trim().TrimEnd('/');
                var model = string.IsNullOrWhiteSpace(saved?.Model) ? definition.DefaultModel : saved!.Model!.Trim();
                providers.Add(new AiProviderConfig(definition.Id, baseUrl, model, saved?.Enabled ?? true));
            }

            var active = stored.ActiveProviderId is { } id && AiProviderCatalog.TryGet(id, out var activeDefinition)
                ? activeDefinition.Id
                : null;
            return new AiProviderSettings(active, providers);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private void WriteFile(AiProviderSettings settings)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(_settingsPath));
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var stored = new StoredSettings(
            settings.ActiveProviderId,
            [.. settings.Providers.Select(item => new StoredProvider(item.Id, item.BaseUrl, item.Model, item.Enabled))]);
        var json = JsonSerializer.Serialize(stored, FileJsonOptions);
        var temp = _settingsPath + ".tmp";
        File.WriteAllText(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        File.Move(temp, _settingsPath, overwrite: true);
    }

    private void LogDegraded(string message)
    {
        _log.Write(new LogEntry(_clock.UtcNow, LogLevel.Warn, Category, LogEvents.AiProviderDegraded, message));
    }

    private sealed record StoredProvider(string? Id, string? BaseUrl, string? Model, bool Enabled);

    private sealed record StoredSettings(string? ActiveProviderId, StoredProvider[]? Providers);
}

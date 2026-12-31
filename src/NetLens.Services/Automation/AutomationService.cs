namespace NetLens.Services.Automation;

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;

/// <summary>自动化服务持久化配置（UI 规范 §26.4.16 / §26.4.17）：WebHook / 转发器目标地址与转发器预算。</summary>
/// <param name="WebHookTarget">WebHook 接口地址（可空表示未配置）。</param>
/// <param name="ForwarderTarget">转发器目标地址（可空表示未配置）。</param>
/// <param name="ForwarderConcurrency">转发并发数（1–16）。</param>
/// <param name="ForwarderQueueCapacity">转发队列上限（1–100000）。</param>
public sealed record AutomationSettings(
    string WebHookTarget,
    string ForwarderTarget,
    int ForwarderConcurrency,
    int ForwarderQueueCapacity)
{
    /// <summary>默认配置：目标为空，并发 4，队列上限 10000。</summary>
    public static AutomationSettings Default { get; } = new(string.Empty, string.Empty, 4, 10000);
}

/// <summary>自动化运行状态快照（UI 只读展示）。</summary>
/// <param name="Owner">当前接管域。</param>
/// <param name="OwnerLabel">接管域中文名。</param>
/// <param name="WebHookRunning">WebHook 是否运行中。</param>
/// <param name="WebHookTarget">WebHook 当前目标地址。</param>
/// <param name="WebHookSuccess">WebHook 成功次数。</param>
/// <param name="WebHookFailure">WebHook 失败次数。</param>
/// <param name="WebHookDropped">WebHook 丢弃次数（非法载荷 / 配额 / 并发上限）。</param>
/// <param name="ForwarderRunning">转发器是否运行中。</param>
/// <param name="ForwarderTarget">转发器当前目标地址。</param>
/// <param name="ForwarderConcurrency">转发并发数。</param>
/// <param name="ForwarderQueueCapacity">转发队列上限。</param>
/// <param name="ForwarderStats">转发器统计（队满丢弃、熔断等）。</param>
/// <param name="WebHookRules">WebHook 规则快照。</param>
/// <param name="ForwarderRules">转发器规则快照。</param>
public sealed record AutomationSnapshot(
    AutomationDomain Owner,
    string OwnerLabel,
    bool WebHookRunning,
    string WebHookTarget,
    long WebHookSuccess,
    long WebHookFailure,
    long WebHookDropped,
    bool ForwarderRunning,
    string ForwarderTarget,
    int ForwarderConcurrency,
    int ForwarderQueueCapacity,
    ForwarderStats ForwarderStats,
    IReadOnlyList<AutomationRule> WebHookRules,
    IReadOnlyList<AutomationRule> ForwarderRules);

/// <summary>
/// 自动化服务（M21 · UI 规范 §26.5）：WebHook / 转发器启停、接管域互斥、预算与计数快照、规则表 CRUD / 排序 / 批量启停 / 导入导出，
/// 以及 <c>config/automation.json</c> 的原子持久化（保存失败保留旧值）。
/// </summary>
public sealed class AutomationService
{
    /// <summary>转发并发数下限。</summary>
    public const int MinConcurrency = 1;

    /// <summary>转发并发数上限。</summary>
    public const int MaxConcurrency = 16;

    /// <summary>转发队列容量上限。</summary>
    public const int MaxQueueCapacity = 100000;

    private static readonly JsonSerializerOptions FileJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly IAutomationGate _gate;
    private readonly IWebHookDispatcher _webHook;
    private readonly IForwarderDispatcher _forwarder;
    private readonly IAutomationRuleStore _rules;
    private readonly ILogSink _log;
    private readonly string? _settingsPath;
    private AutomationSettings _settings = AutomationSettings.Default;
    private bool _loaded;

    /// <summary>构造自动化服务。</summary>
    /// <param name="gate">接管域互斥门。</param>
    /// <param name="webHook">WebHook 分发器。</param>
    /// <param name="forwarder">转发器。</param>
    /// <param name="rules">规则存储。</param>
    /// <param name="log">日志（配置保存失败写 <c>HOK-2001</c>）。</param>
    /// <param name="settingsPath">配置文件路径（可空表示仅内存配置，不落盘）。</param>
    public AutomationService(
        IAutomationGate gate,
        IWebHookDispatcher webHook,
        IForwarderDispatcher forwarder,
        IAutomationRuleStore rules,
        ILogSink log,
        string? settingsPath = null)
    {
        ArgumentNullException.ThrowIfNull(gate);
        ArgumentNullException.ThrowIfNull(webHook);
        ArgumentNullException.ThrowIfNull(forwarder);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(log);
        _gate = gate;
        _webHook = webHook;
        _forwarder = forwarder;
        _rules = rules;
        _log = log;
        _settingsPath = settingsPath;
    }

    /// <summary>配置文件路径（未配置时为 <c>null</c>）。</summary>
    public string? SettingsPath => _settingsPath;

    /// <summary>最近一次加载 / 保存后的配置快照。</summary>
    public AutomationSettings Settings => _settings;

    /// <summary>当前接管域。</summary>
    public AutomationDomain Owner => _gate.Owner;

    /// <summary>当前接管域中文名。</summary>
    public static string OwnerLabel(AutomationDomain domain) => domain switch
    {
        AutomationDomain.WebHook => "WebHook",
        AutomationDomain.Forwarder => "转发器",
        _ => "内置规则",
    };

    /// <summary>WebHook 分发器（供测试与宿主直接访问）。</summary>
    public IWebHookDispatcher WebHook => _webHook;

    /// <summary>转发器（供测试与宿主直接访问）。</summary>
    public IForwarderDispatcher Forwarder => _forwarder;

    /// <summary>规则存储（供测试与宿主直接访问）。</summary>
    public IAutomationRuleStore Rules => _rules;

    /// <summary>读取配置（文件缺失或损坏时回退默认值，不覆盖原文件）。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task<AutomationSettings> LoadAsync(CancellationToken ct = default)
    {
        if (_loaded)
        {
            return _settings;
        }

        _loaded = true;
        if (string.IsNullOrWhiteSpace(_settingsPath) || !File.Exists(_settingsPath))
        {
            _settings = AutomationSettings.Default;
            return _settings;
        }

        try
        {
            var json = await File.ReadAllTextAsync(_settingsPath, ct).ConfigureAwait(false);
            var loaded = JsonSerializer.Deserialize<AutomationSettings>(json, FileJsonOptions);
            _settings = loaded is null ? AutomationSettings.Default : Normalize(loaded);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _settings = AutomationSettings.Default;
        }

        return _settings;
    }

    /// <summary>校验并保存配置（原子写；校验失败或写盘失败时保留旧值）。</summary>
    /// <param name="settings">新配置。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<AutomationSettings> SaveSettingsAsync(AutomationSettings settings, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = Validate(settings);
        await WriteSettingsAsync(normalized, ct).ConfigureAwait(false);
        _settings = normalized;
        _loaded = true;
        return _settings;
    }

    /// <summary>读取运行状态快照。</summary>
    public AutomationSnapshot Snapshot()
    {
        var webHookTarget = _webHook.TargetUrl;
        var forwarderTarget = _forwarder.TargetUrl;
        var webHookStats = _webHook.Stats;
        return new AutomationSnapshot(
            _gate.Owner,
            OwnerLabel(_gate.Owner),
            _webHook.IsRunning,
            webHookTarget,
            webHookStats.Success,
            webHookStats.Failure,
            webHookStats.Dropped,
            _forwarder.IsRunning,
            forwarderTarget,
            _settings.ForwarderConcurrency,
            _settings.ForwarderQueueCapacity,
            _forwarder.Stats,
            _rules.Snapshot(AutomationDomain.WebHook),
            _rules.Snapshot(AutomationDomain.Forwarder));
    }

    /// <summary>启动 WebHook 服务（校验地址、申请接管域，成功后记住目标地址）。</summary>
    /// <param name="targetUrl">接口地址（http / https 绝对 URL）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task StartWebHookAsync(string targetUrl, CancellationToken ct = default)
    {
        var uri = ValidateUrl(targetUrl, "WebHook 接口地址");
        await _webHook.StartAsync(uri.AbsoluteUri, ct).ConfigureAwait(false);
        await PersistTargetAsync(_settings with { WebHookTarget = uri.AbsoluteUri }, ct).ConfigureAwait(false);
    }

    /// <summary>停止 WebHook 服务（幂等，释放接管域）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task StopWebHookAsync(CancellationToken ct = default) => _webHook.StopAsync(ct);

    /// <summary>发送一条固定样例测试回调并返回响应结果。</summary>
    /// <param name="targetUrl">接口地址（http / https 绝对 URL）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AutomationDispatchResult> TestWebHookAsync(string targetUrl, CancellationToken ct = default)
    {
        var uri = ValidateUrl(targetUrl, "WebHook 接口地址");
        return _webHook.TestAsync(uri.AbsoluteUri, ct);
    }

    /// <summary>
    /// 外部决策透传（F74）：把 JSON 决策载荷发给当前 WebHook 目标并读回 <c>{"decision":"allow|deny"}</c>；
    /// 未启动 / 载荷非法 / 超时 / 无法识别一律返回 <see cref="AutomationDecisionKind.Fallback"/>，不抛异常。
    /// </summary>
    /// <param name="payloadJson">决策请求 JSON 载荷。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AutomationDecision> DecideWebHookAsync(string payloadJson, CancellationToken ct = default) =>
        _webHook.DecideAsync(payloadJson, ct);

    /// <summary>启动转发器（校验地址与预算、申请接管域，成功后记住目标与预算）。</summary>
    /// <param name="targetUrl">转发目标地址（http / https 绝对 URL）。</param>
    /// <param name="concurrency">并发数（1–16）。</param>
    /// <param name="queueCapacity">队列上限（1–100000）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task StartForwarderAsync(string targetUrl, int concurrency, int queueCapacity, CancellationToken ct = default)
    {
        var uri = ValidateUrl(targetUrl, "转发目标地址");
        EnsureBudget(concurrency, queueCapacity);
        await _forwarder.StartAsync(uri.AbsoluteUri, concurrency, queueCapacity, ct).ConfigureAwait(false);
        await PersistTargetAsync(_settings with
        {
            ForwarderTarget = uri.AbsoluteUri,
            ForwarderConcurrency = concurrency,
            ForwarderQueueCapacity = queueCapacity,
        }, ct).ConfigureAwait(false);
    }

    /// <summary>停止转发器（幂等，清空队列并释放接管域）。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task StopForwarderAsync(CancellationToken ct = default) => _forwarder.StopAsync(ct);

    /// <summary>发送一条固定样例测试转发并返回响应结果。</summary>
    /// <param name="targetUrl">转发目标地址（http / https 绝对 URL）。</param>
    /// <param name="ct">取消令牌。</param>
    public Task<AutomationDispatchResult> TestForwarderAsync(string targetUrl, CancellationToken ct = default)
    {
        var uri = ValidateUrl(targetUrl, "转发目标地址");
        return _forwarder.TestAsync(uri.AbsoluteUri, ct);
    }

    /// <summary>把一条 JSON 载荷放入转发队列（未启动、熔断中或队满时丢弃并返回 <c>false</c>）。</summary>
    /// <param name="payloadJson">JSON 载荷。</param>
    public bool Enqueue(string payloadJson) => _forwarder.Enqueue(payloadJson);

    /// <summary>按当前并发把队列中的载荷发出。</summary>
    /// <param name="ct">取消令牌。</param>
    public Task FlushForwarderAsync(CancellationToken ct = default) => _forwarder.FlushAsync(ct);

    /// <summary>申请接管域（互斥：当前由其他服务接管时返回 <c>false</c> 并给出原因）。</summary>
    /// <param name="domain">目标接管域。</param>
    /// <param name="error">失败原因。</param>
    public bool Acquire(AutomationDomain domain, out string? error) => _gate.Acquire(domain, out error);

    /// <summary>释放接管域（回到内置规则）。</summary>
    /// <param name="domain">要释放的域。</param>
    public bool Release(AutomationDomain domain) => _gate.Release(domain);

    /// <summary>一键恢复内置规则：停止接管中的分发器、释放接管域，并把两域规则恢复为默认规则。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task RestoreBuiltInRulesAsync(CancellationToken ct = default)
    {
        if (_webHook.IsRunning)
        {
            await _webHook.StopAsync(ct).ConfigureAwait(false);
        }

        if (_forwarder.IsRunning)
        {
            await _forwarder.StopAsync(ct).ConfigureAwait(false);
        }

        if (_gate.Owner != AutomationDomain.BuiltInRules)
        {
            _gate.Release(_gate.Owner);
        }

        _rules.RestoreDefaults(AutomationDomain.WebHook);
        _rules.RestoreDefaults(AutomationDomain.Forwarder);
    }

    /// <summary>读取指定域的规则快照。</summary>
    /// <param name="domain">域。</param>
    public IReadOnlyList<AutomationRule> RulesOf(AutomationDomain domain) => _rules.Snapshot(domain);

    /// <summary>新增规则（名称或条件为空时由存储补默认值）。</summary>
    /// <param name="domain">域。</param>
    /// <param name="name">规则名称。</param>
    /// <param name="match">匹配条件。</param>
    public AutomationRule AddRule(AutomationDomain domain, string? name, string? match) => _rules.Add(domain, name, match);

    /// <summary>更新规则（保留原序号）。</summary>
    /// <param name="rule">规则。</param>
    public bool UpdateRule(AutomationRule rule) => _rules.Update(rule);

    /// <summary>删除单条规则。</summary>
    /// <param name="id">规则标识。</param>
    public bool RemoveRule(Guid id) => _rules.Remove(id);

    /// <summary>在所属域内上移 / 下移规则（<paramref name="delta"/> 为负上移、为正下移）。</summary>
    /// <param name="id">规则标识。</param>
    /// <param name="delta">偏移。</param>
    public bool MoveRule(Guid id, int delta) => _rules.Move(id, delta);

    /// <summary>批量启用 / 停用规则，返回实际变更数。</summary>
    /// <param name="ids">规则标识集合。</param>
    /// <param name="enabled">是否启用。</param>
    public int SetRulesEnabled(IEnumerable<Guid> ids, bool enabled) => _rules.SetEnabled(ids, enabled);

    /// <summary>批量删除规则，返回实际删除数。</summary>
    /// <param name="ids">规则标识集合。</param>
    public int RemoveRules(IEnumerable<Guid> ids) => _rules.RemoveMany(ids);

    /// <summary>恢复指定域的默认规则。</summary>
    /// <param name="domain">域。</param>
    public void RestoreDefaultRules(AutomationDomain domain) => _rules.RestoreDefaults(domain);

    /// <summary>导出指定域规则为 JSON 数组（名称 / 条件 / 启用）。</summary>
    /// <param name="domain">域。</param>
    public string ExportRules(AutomationDomain domain)
    {
        var items = _rules.Snapshot(domain)
            .Select(static rule => new AutomationRuleExport(rule.Name, rule.Match, rule.Enabled))
            .ToList();
        return JsonSerializer.Serialize(items, ExportJsonOptions);
    }

    /// <summary>导入规则（追加到指定域；跳过空项，返回实际导入条数）。</summary>
    /// <param name="domain">域。</param>
    /// <param name="json">JSON 数组（名称 / 条件 / 启用）。</param>
    public int ImportRules(AutomationDomain domain, string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_rules_json", "导入内容为空，需要规则 JSON 数组。"));
        }

        List<AutomationRuleExport?>? items;
        try
        {
            items = JsonSerializer.Deserialize<List<AutomationRuleExport?>>(json, FileJsonOptions);
        }
        catch (JsonException)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_rules_json", "导入内容不是合法的规则 JSON 数组。"));
        }

        if (items is null)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_rules_json", "导入内容不是合法的规则 JSON 数组。"));
        }

        var added = 0;
        foreach (var item in items)
        {
            if (item is null || (string.IsNullOrWhiteSpace(item.Name) && string.IsNullOrWhiteSpace(item.Match)))
            {
                continue;
            }

            var rule = _rules.Add(domain, item.Name, item.Match);
            if (item.Enabled == rule.Enabled)
            {
                added++;
                continue;
            }

            if (_rules.Update(rule with { Enabled = item.Enabled }))
            {
                added++;
            }
        }

        return added;
    }

    private static AutomationSettings Normalize(AutomationSettings settings)
    {
        var concurrency = settings.ForwarderConcurrency is >= MinConcurrency and <= MaxConcurrency
            ? settings.ForwarderConcurrency
            : AutomationSettings.Default.ForwarderConcurrency;
        var queue = settings.ForwarderQueueCapacity is >= 1 and <= MaxQueueCapacity
            ? settings.ForwarderQueueCapacity
            : AutomationSettings.Default.ForwarderQueueCapacity;
        return new AutomationSettings(
            settings.WebHookTarget ?? string.Empty,
            settings.ForwarderTarget ?? string.Empty,
            concurrency,
            queue);
    }

    private static AutomationSettings Validate(AutomationSettings settings)
    {
        var webHookTarget = NormalizeOptionalUrl(settings.WebHookTarget, "WebHook 接口地址");
        var forwarderTarget = NormalizeOptionalUrl(settings.ForwarderTarget, "转发目标地址");
        EnsureBudget(settings.ForwarderConcurrency, settings.ForwarderQueueCapacity);
        return new AutomationSettings(webHookTarget, forwarderTarget, settings.ForwarderConcurrency, settings.ForwarderQueueCapacity);
    }

    private static void EnsureBudget(int concurrency, int queueCapacity)
    {
        if (concurrency is < MinConcurrency or > MaxConcurrency)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "automation.invalid_concurrency",
                $"转发并发数必须在 {MinConcurrency}–{MaxConcurrency} 之间（当前 {concurrency}）。"));
        }

        if (queueCapacity is < 1 or > MaxQueueCapacity)
        {
            throw new NetLensException(new ErrorInfo(
                ErrorKind.Validation,
                "automation.invalid_queue_capacity",
                $"队列上限必须在 1–{MaxQueueCapacity} 之间（当前 {queueCapacity}）。"));
        }
    }

    private static string NormalizeOptionalUrl(string? url, string label)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return string.Empty;
        }

        return ValidateUrl(url, label).AbsoluteUri;
    }

    private static Uri ValidateUrl(string? url, string label)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_url", $"{label}不能为空，必须是 http 或 https 的绝对 URL。"));
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "automation.invalid_url", $"{label}必须是 http 或 https 的绝对 URL。"));
        }

        return uri;
    }

    private async Task PersistTargetAsync(AutomationSettings next, CancellationToken ct)
    {
        try
        {
            await WriteSettingsAsync(next, ct).ConfigureAwait(false);
            _settings = next;
            _loaded = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Write(new LogEntry(
                DateTimeOffset.UtcNow,
                LogLevel.Warn,
                "Automation",
                LogEvents.WebHookTargetFailed,
                $"自动化配置保存失败，保留旧配置：{ex.Message}"));
        }
    }

    private async Task WriteSettingsAsync(AutomationSettings settings, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_settingsPath))
        {
            return;
        }

        var json = JsonSerializer.Serialize(settings, FileJsonOptions);
        var directory = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temp = _settingsPath + ".tmp";
        await File.WriteAllTextAsync(temp, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), ct).ConfigureAwait(false);
        File.Move(temp, _settingsPath, overwrite: true);
    }

    /// <summary>规则导入 / 导出条目（名称 / 匹配条件 / 启用）。</summary>
    /// <param name="Name">规则名称。</param>
    /// <param name="Match">匹配条件。</param>
    /// <param name="Enabled">是否启用。</param>
    public sealed record AutomationRuleExport(string Name, string Match, bool Enabled);
}

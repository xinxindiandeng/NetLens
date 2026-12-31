namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Services.Automation;

/// <summary>
/// WebHook 面板视图模型（UI 规范 §26.4.16）：接口地址校验、启动 / 停止、测试回调、接管域展示与一键恢复内置规则、
/// 规则表增删启停排序与恢复默认；失败原因中文写状态行，日志事件由分发器写 <c>HOK-1001</c> / <c>HOK-200x</c>。
/// </summary>
public sealed class WebHookViewModel : ObservableObject
{
    /// <summary>决策测试用的固定样例载荷（与代理转发侧外发摘要同形，便于对照）。</summary>
    private const string DecisionSamplePayload =
        "{\"event\":\"netlens.webhook.decision\",\"method\":\"GET\",\"url\":\"http://example.com/\",\"host\":\"example.com\",\"path\":\"/\",\"query\":\"\"}";

    private readonly AutomationService? _service;

    private string _targetUrl = string.Empty;
    private bool _running;
    private string _stateText = "未启动";
    private string _ownerText = "当前接管域：内置规则";
    private string _yieldRulesText = "内置规则：—";
    private string _statsText = "成功 0 · 失败 0 · 丢弃 0";
    private string _statusText;
    private string _ruleName = string.Empty;
    private string _ruleMatch = string.Empty;
    private AutomationRule? _selectedRule;
    private string _rulesSummary = "0 条规则";
    private string _testOutput = "尚未测试。";

    /// <summary>构造视图模型。</summary>
    /// <param name="service">自动化服务（可空表示宿主未装配）。</param>
    public WebHookViewModel(AutomationService? service)
    {
        _service = service;
        _statusText = service is null ? "自动化服务未装配（宿主未注册服务）" : "尚未读取 WebHook 状态";
    }

    /// <summary>WebHook 规则列表（按序号升序）。</summary>
    public ObservableCollection<AutomationRule> Rules { get; } = [];

    /// <summary>帮助页签本地静态内容（不加载远程页面）。</summary>
    public string HelpText { get; } =
        "WebHook 用于把命中规则的事件以 JSON 回调发送到指定 http / https 地址。\n"
        + "· 启动前需填写接口地址，且同一时刻只允许 WebHook 或转发器之一接管（内置规则让位）。\n"
        + "· 回调默认 2 秒超时、每目标并发上限 4、每秒配额 20；失败 / 超时按 fail-open 处理并记 HOK-2001。\n"
        + "· 载荷不是合法 JSON 记 HOK-2003；超出配额或并发上限记 HOK-2002，均计入丢弃计数。\n"
        + "· 测试回调发送固定样例 {\"event\":\"netlens.webhook.test\",\"source\":\"NetLens\"}，不改变运行态与计数。\n"
        + "· 决策测试（F74）发送固定样例请求摘要并读回 {\"decision\":\"allow|deny\"}；无法识别 / 超时回落内置规则（RUL-2006）。\n"
        + "· 一键恢复内置规则会停止运行中的分发器、解除接管并把两域规则恢复为默认规则。";

    /// <summary>接口地址（http / https 绝对 URL）。</summary>
    public string TargetUrl
    {
        get => _targetUrl;
        set
        {
            if (SetProperty(ref _targetUrl, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(CanStart));
            }
        }
    }

    /// <summary>是否运行中。</summary>
    public bool IsRunning
    {
        get => _running;
        private set
        {
            if (SetProperty(ref _running, value))
            {
                OnPropertyChanged(nameof(CanStart));
                OnPropertyChanged(nameof(CanStop));
            }
        }
    }

    /// <summary>启动按钮是否可用（目标未配置或已在运行时禁用）。</summary>
    public bool CanStart => !IsRunning && !string.IsNullOrWhiteSpace(TargetUrl);

    /// <summary>停止按钮是否可用。</summary>
    public bool CanStop => IsRunning;

    /// <summary>头部状态标签文本。</summary>
    public string StateText
    {
        get => _stateText;
        private set => SetProperty(ref _stateText, value);
    }

    /// <summary>当前接管域文本。</summary>
    public string OwnerText
    {
        get => _ownerText;
        private set => SetProperty(ref _ownerText, value);
    }

    /// <summary>接管时让位的内置规则列表。</summary>
    public string YieldRulesText
    {
        get => _yieldRulesText;
        private set => SetProperty(ref _yieldRulesText, value);
    }

    /// <summary>回调计数（成功 / 失败 / 丢弃）。</summary>
    public string StatsText
    {
        get => _statsText;
        private set => SetProperty(ref _statsText, value);
    }

    /// <summary>状态行文本（失败原因以中文给出）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>新增规则名称输入。</summary>
    public string RuleName
    {
        get => _ruleName;
        set => SetProperty(ref _ruleName, value ?? string.Empty);
    }

    /// <summary>新增规则匹配条件输入。</summary>
    public string RuleMatch
    {
        get => _ruleMatch;
        set => SetProperty(ref _ruleMatch, value ?? string.Empty);
    }

    /// <summary>当前选中的规则。</summary>
    public AutomationRule? SelectedRule
    {
        get => _selectedRule;
        private set
        {
            if (SetProperty(ref _selectedRule, value))
            {
                OnPropertyChanged(nameof(SelectedRuleText));
            }
        }
    }

    /// <summary>选中规则说明（未选中给提示）。</summary>
    public string SelectedRuleText => _selectedRule is null
        ? "未选中规则"
        : $"#{_selectedRule.Order} {_selectedRule.Name}（{(_selectedRule.Enabled ? "启用" : "停用")}）";

    /// <summary>规则数量摘要。</summary>
    public string RulesSummary
    {
        get => _rulesSummary;
        private set => SetProperty(ref _rulesSummary, value);
    }

    /// <summary>测试回调结果输出。</summary>
    public string TestOutput
    {
        get => _testOutput;
        private set => SetProperty(ref _testOutput, value);
    }

    /// <summary>选中指定规则（表格行点击）。</summary>
    /// <param name="rule">规则。</param>
    public void SelectRule(AutomationRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        SelectedRule = rule;
    }

    /// <summary>读取 WebHook 状态与规则表。</summary>
    public Task RefreshAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        Apply(_service.Snapshot());
        if (string.IsNullOrWhiteSpace(TargetUrl) && !string.IsNullOrWhiteSpace(_service.Settings.WebHookTarget))
        {
            TargetUrl = _service.Settings.WebHookTarget;
        }

        StatusText = $"已读取 WebHook 状态：{(IsRunning ? "运行中" : "未启动")}，{Rules.Count} 条规则。";
        return Task.CompletedTask;
    }

    /// <summary>启动 WebHook 服务（校验地址与接管域）。</summary>
    public async Task StartAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        if (string.IsNullOrWhiteSpace(TargetUrl))
        {
            StatusText = "失败：请先填写接口地址（http / https）。";
            return;
        }

        try
        {
            await _service.StartWebHookAsync(TargetUrl).ConfigureAwait(true);
            Apply(_service.Snapshot());
            StatusText = $"WebHook 服务已启动：{TargetUrl.Trim()}";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>停止 WebHook 服务（释放接管域）。</summary>
    public async Task StopAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        try
        {
            await _service.StopWebHookAsync().ConfigureAwait(true);
            Apply(_service.Snapshot());
            StatusText = "WebHook 服务已停止，接管域已释放。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>发送固定样例测试回调并展示响应。</summary>
    public async Task TestAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        if (string.IsNullOrWhiteSpace(TargetUrl))
        {
            StatusText = "失败：请先填写接口地址（http / https）。";
            return;
        }

        try
        {
            StatusText = "正在发送测试回调…";
            var result = await _service.TestWebHookAsync(TargetUrl).ConfigureAwait(true);
            TestOutput = result.Ok
                ? $"成功（HTTP {result.StatusCode}，{result.ElapsedMs} ms）：{result.Message}"
                : $"失败（HTTP {result.StatusCode}，{result.ElapsedMs} ms，HOK-2001）：{result.Message}";
            StatusText = result.Ok
                ? $"测试回调成功：HTTP {result.StatusCode}（{result.ElapsedMs} ms）。"
                : $"测试回调失败：{result.Message}";
            if (_service is not null)
            {
                Apply(_service.Snapshot());
            }
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>
    /// 决策测试（F74）：把固定样例请求摘要发给当前 WebHook 目标，展示外部决策结果
    /// （放行 / 拒绝 / 回落内置规则）；失败原因写状态行，不改变运行态。
    /// </summary>
    public async Task TestDecisionAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        try
        {
            StatusText = "正在请求外部决策…";
            var decision = await _service.DecideWebHookAsync(DecisionSamplePayload).ConfigureAwait(true);
            TestOutput = decision.Kind switch
            {
                AutomationDecisionKind.Allow => $"外部决策：放行（HTTP {decision.StatusCode}）",
                AutomationDecisionKind.Deny => $"外部决策：拒绝（HTTP {decision.StatusCode}）：{decision.Reason}",
                _ => $"外部决策：回落内置规则（HTTP {decision.StatusCode}）：{decision.Reason}",
            };
            StatusText = decision.Kind == AutomationDecisionKind.Fallback
                ? $"决策测试回落内置规则：{decision.Reason}"
                : $"决策测试命中：{(decision.Kind == AutomationDecisionKind.Allow ? "放行" : "拒绝")}（HTTP {decision.StatusCode}）。";
            if (_service is not null)
            {
                Apply(_service.Snapshot());
            }
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>由 WebHook 接管（内置规则让位；当前由转发器接管时拒绝）。</summary>
    public Task TakeOverAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        if (!_service.Acquire(AutomationDomain.WebHook, out var error))
        {
            StatusText = $"失败：{error ?? "无法取得接管权。"}";
            return Task.CompletedTask;
        }

        Apply(_service.Snapshot());
        StatusText = "已由 WebHook 接管：内置规则让位（接管前请确认已停止旧分发器）。";
        return Task.CompletedTask;
    }

    /// <summary>一键恢复内置规则：停止分发器、解除接管并恢复默认规则。</summary>
    public async Task RestoreBuiltInAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        try
        {
            await _service.RestoreBuiltInRulesAsync().ConfigureAwait(true);
            Apply(_service.Snapshot());
            StatusText = "已恢复内置规则：接管解除，WebHook / 转发器规则恢复默认。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }
    }

    /// <summary>新增一条规则。</summary>
    public Task AddRuleAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        var rule = _service.AddRule(AutomationDomain.WebHook, RuleName, RuleMatch);
        RuleName = string.Empty;
        RuleMatch = string.Empty;
        Apply(_service.Snapshot());
        SelectById(rule.Id);
        StatusText = $"已新增规则「{rule.Name}」（#{rule.Order}）。";
        return Task.CompletedTask;
    }

    /// <summary>启用 / 停用选中规则。</summary>
    public Task ToggleRuleAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        if (_selectedRule is null)
        {
            StatusText = "失败：请先选中一条规则。";
            return Task.CompletedTask;
        }

        var next = !_selectedRule.Enabled;
        if (!_service.UpdateRule(_selectedRule with { Enabled = next }))
        {
            StatusText = "失败：规则已不存在，请刷新。";
            return Task.CompletedTask;
        }

        Apply(_service.Snapshot());
        SelectById(_selectedRule.Id);
        StatusText = $"规则「{_selectedRule?.Name}」已{(next ? "启用" : "停用")}。";
        return Task.CompletedTask;
    }

    /// <summary>上移 / 下移选中规则（delta 为 -1 / +1）。</summary>
    public Task MoveRuleAsync(int delta)
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        if (_selectedRule is null)
        {
            StatusText = "失败：请先选中一条规则。";
            return Task.CompletedTask;
        }

        var id = _selectedRule.Id;
        var moved = _service.MoveRule(id, delta);
        Apply(_service.Snapshot());
        SelectById(id);
        StatusText = moved ? $"规则已{(delta < 0 ? "上移" : "下移")}。" : "规则已在边界，无法继续移动。";
        return Task.CompletedTask;
    }

    /// <summary>删除选中规则。</summary>
    public Task RemoveRuleAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        if (_selectedRule is null)
        {
            StatusText = "失败：请先选中一条规则。";
            return Task.CompletedTask;
        }

        var name = _selectedRule.Name;
        var removed = _service.RemoveRule(_selectedRule.Id);
        SelectedRule = null;
        Apply(_service.Snapshot());
        StatusText = removed ? $"已删除规则「{name}」。" : "失败：规则已不存在，请刷新。";
        return Task.CompletedTask;
    }

    /// <summary>恢复 WebHook 默认规则。</summary>
    public Task RestoreDefaultRulesAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        _service.RestoreDefaultRules(AutomationDomain.WebHook);
        SelectedRule = null;
        Apply(_service.Snapshot());
        StatusText = "已恢复 WebHook 默认规则。";
        return Task.CompletedTask;
    }

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>视图层回写状态文本（内部使用）。</summary>
    internal void ReportStatus(string text) => StatusText = text;

    private void Apply(AutomationSnapshot snapshot)
    {
        IsRunning = snapshot.WebHookRunning;
        StateText = snapshot.WebHookRunning
            ? $"运行中：{SafeTarget(snapshot.WebHookTarget)}"
            : "未启动";
        OwnerText = $"当前接管域：{snapshot.OwnerLabel}";
        var yielded = snapshot.WebHookRules.Where(static rule => rule.Enabled).Select(static rule => rule.Name).ToList();
        YieldRulesText = yielded.Count == 0
            ? "内置规则让位：无启用规则"
            : $"内置规则让位：{string.Join("、", yielded)}";
        StatsText = $"成功 {snapshot.WebHookSuccess} · 失败 {snapshot.WebHookFailure} · 丢弃 {snapshot.WebHookDropped}";

        var keepId = _selectedRule?.Id;
        Rules.Clear();
        foreach (var rule in snapshot.WebHookRules)
        {
            Rules.Add(rule);
        }

        SelectedRule = keepId is null ? null : Rules.FirstOrDefault(rule => rule.Id == keepId.Value);
        RulesSummary = $"{Rules.Count} 条规则（启用 {Rules.Count(static rule => rule.Enabled)}）";
        OnPropertyChanged(nameof(SelectedRuleText));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanStop));
    }

    private void SelectById(Guid id) => SelectedRule = Rules.FirstOrDefault(rule => rule.Id == id);

    private static string SafeTarget(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }
}

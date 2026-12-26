namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Services.Automation;

/// <summary>
/// 转发器面板视图模型（UI 规范 §26.4.17）：启停、并发数（1–16）与队列上限（≤100000）校验保存、目标地址与测试转发、
/// 规则表增删启停排序 / 导入导出 / 全选与批量操作，以及丢弃计数只读展示（<c>FWD-200x</c>）。
/// </summary>
public sealed class ForwarderViewModel : ObservableObject
{
    private readonly AutomationService? _service;
    private readonly HashSet<Guid> _checked = [];

    private string _targetUrl = string.Empty;
    private string _concurrencyText = "4";
    private string _queueCapacityText = "10000";
    private bool _running;
    private string _stateText = "未启动";
    private string _ownerText = "当前接管域：内置规则";
    private string _statsText = "队列 0 · 已发 0 · 失败 0 · 丢弃 0";
    private string _droppedText = "丢弃 0（队满 / 熔断 / 未启动）";
    private string _statusText;
    private string _ruleName = string.Empty;
    private string _ruleMatch = string.Empty;
    private AutomationRule? _selectedRule;
    private string _rulesSummary = "0 条规则";
    private string _rulesJson = string.Empty;
    private string _testOutput = "尚未测试。";
    private bool _allSelected;

    /// <summary>构造视图模型。</summary>
    /// <param name="service">自动化服务（可空表示宿主未装配）。</param>
    public ForwarderViewModel(AutomationService? service)
    {
        _service = service;
        _statusText = service is null ? "自动化服务未装配（宿主未注册服务）" : "尚未读取转发器状态";
    }

    /// <summary>转发器规则列表（按序号升序）。</summary>
    public ObservableCollection<AutomationRule> Rules { get; } = [];

    /// <summary>帮助页签本地静态内容（不加载远程页面）。</summary>
    public string HelpText { get; } =
        "转发器把命中规则的事件放入有界队列并并发转发到目标地址。\n"
        + "· 并发数 1–16、队列上限 1–100000，越界拒绝保存并保留旧配置。\n"
        + "· 队满、熔断中或未启动时入队会被丢弃并计入丢弃计数（队满记 FWD-2002）。\n"
        + "· 目标连续失败 3 次熔断 30 秒（记 FWD-2003），期间入队丢弃，冷却结束后自动恢复。\n"
        + "· 同一时刻只允许 WebHook 或转发器之一接管；启动前请停止另一个服务。\n"
        + "· 规则表支持新增、启停、上下移动、批量勾选启停 / 删除、导入导出 JSON 与恢复默认。";

    /// <summary>转发目标地址（http / https 绝对 URL）。</summary>
    public string TargetUrl
    {
        get => _targetUrl;
        set => SetProperty(ref _targetUrl, value ?? string.Empty);
    }

    /// <summary>并发数输入文本（1–16）。</summary>
    public string ConcurrencyText
    {
        get => _concurrencyText;
        set => SetProperty(ref _concurrencyText, value ?? string.Empty);
    }

    /// <summary>队列上限输入文本（1–100000）。</summary>
    public string QueueCapacityText
    {
        get => _queueCapacityText;
        set => SetProperty(ref _queueCapacityText, value ?? string.Empty);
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

    /// <summary>转发计数（队列 / 已发 / 失败 / 丢弃 / 熔断）。</summary>
    public string StatsText
    {
        get => _statsText;
        private set => SetProperty(ref _statsText, value);
    }

    /// <summary>丢弃计数（只读）。</summary>
    public string DroppedText
    {
        get => _droppedText;
        private set => SetProperty(ref _droppedText, value);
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

    /// <summary>规则导入 / 导出 JSON 文本。</summary>
    public string RulesJson
    {
        get => _rulesJson;
        set => SetProperty(ref _rulesJson, value ?? string.Empty);
    }

    /// <summary>是否全选（批量勾选）。</summary>
    public bool AllSelected
    {
        get => _allSelected;
        set
        {
            if (SetProperty(ref _allSelected, value))
            {
                ToggleAll(value);
            }
        }
    }

    /// <summary>测试转发结果输出。</summary>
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

    /// <summary>查询指定规则是否被勾选（批量操作用）。</summary>
    /// <param name="id">规则 Id。</param>
    public bool IsChecked(Guid id) => _checked.Contains(id);

    /// <summary>切换指定规则的勾选状态。</summary>
    /// <param name="id">规则 Id。</param>
    public void ToggleCheck(Guid id)
    {
        if (!_checked.Remove(id))
        {
            _checked.Add(id);
        }

        RefreshCheckState();
    }

    /// <summary>读取转发器状态、预算与规则表。</summary>
    public Task RefreshAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        Apply(_service.Snapshot());
        var settings = _service.Settings;
        if (string.IsNullOrWhiteSpace(TargetUrl) && !string.IsNullOrWhiteSpace(settings.ForwarderTarget))
        {
            TargetUrl = settings.ForwarderTarget;
        }

        if (!IsRunning)
        {
            ConcurrencyText = settings.ForwarderConcurrency.ToString(CultureInfo.InvariantCulture);
            QueueCapacityText = settings.ForwarderQueueCapacity.ToString(CultureInfo.InvariantCulture);
        }

        StatusText = $"已读取转发器状态：{(IsRunning ? "运行中" : "未启动")}，{Rules.Count} 条规则。";
        return Task.CompletedTask;
    }

    /// <summary>启用转发器（校验地址与并发 / 队列预算，申请接管域）。</summary>
    public async Task StartAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        if (string.IsNullOrWhiteSpace(TargetUrl))
        {
            StatusText = "失败：请先填写转发目标地址（http / https）。";
            return;
        }

        if (!TryParseBudget(out var concurrency, out var queueCapacity, out var error))
        {
            StatusText = $"失败：{error}";
            return;
        }

        try
        {
            await _service.StartForwarderAsync(TargetUrl, concurrency, queueCapacity).ConfigureAwait(true);
            Apply(_service.Snapshot());
            StatusText = $"转发器已启动：{TargetUrl.Trim()}（并发 {concurrency}，队列上限 {queueCapacity}）";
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

    /// <summary>停止转发器（清空队列并释放接管域）。</summary>
    public async Task StopAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        try
        {
            await _service.StopForwarderAsync().ConfigureAwait(true);
            Apply(_service.Snapshot());
            StatusText = "转发器已停止，队列已清空，接管域已释放。";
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

    /// <summary>发送固定样例测试转发并展示响应。</summary>
    public async Task TestAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        if (string.IsNullOrWhiteSpace(TargetUrl))
        {
            StatusText = "失败：请先填写转发目标地址（http / https）。";
            return;
        }

        try
        {
            StatusText = "正在发送测试转发…";
            var result = await _service.TestForwarderAsync(TargetUrl).ConfigureAwait(true);
            TestOutput = result.Ok
                ? $"成功（HTTP {result.StatusCode}，{result.ElapsedMs} ms）：{result.Message}"
                : $"失败（HTTP {result.StatusCode}，{result.ElapsedMs} ms，FWD-2001）：{result.Message}";
            StatusText = result.Ok
                ? $"测试转发成功：HTTP {result.StatusCode}（{result.ElapsedMs} ms）。"
                : $"测试转发失败：{result.Message}";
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

    /// <summary>保存转发器配置（地址与预算；越界拒绝并保留旧值）。</summary>
    public async Task SaveSettingsAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return;
        }

        if (!TryParseBudget(out var concurrency, out var queueCapacity, out var error))
        {
            StatusText = $"失败：{error}";
            return;
        }

        try
        {
            var current = _service.Settings;
            await _service.SaveSettingsAsync(current with
            {
                ForwarderTarget = TargetUrl.Trim(),
                ForwarderConcurrency = concurrency,
                ForwarderQueueCapacity = queueCapacity,
            }).ConfigureAwait(true);
            Apply(_service.Snapshot());
            StatusText = $"已保存转发器配置（并发 {concurrency}，队列上限 {queueCapacity}；写盘失败时保留旧值）。";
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

        var rule = _service.AddRule(AutomationDomain.Forwarder, RuleName, RuleMatch);
        RuleName = string.Empty;
        RuleMatch = string.Empty;
        Apply(_service.Snapshot());
        SelectedRule = Rules.FirstOrDefault(row => row.Id == rule.Id);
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

        var id = _selectedRule.Id;
        var name = _selectedRule.Name;
        var next = !_selectedRule.Enabled;
        if (!_service.UpdateRule(_selectedRule with { Enabled = next }))
        {
            StatusText = "失败：规则已不存在，请刷新。";
            return Task.CompletedTask;
        }

        Apply(_service.Snapshot());
        SelectedRule = Rules.FirstOrDefault(row => row.Id == id);
        StatusText = $"规则「{name}」已{(next ? "启用" : "停用")}。";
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
        SelectedRule = Rules.FirstOrDefault(row => row.Id == id);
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

        var id = _selectedRule.Id;
        var name = _selectedRule.Name;
        var removed = _service.RemoveRule(id);
        _checked.Remove(id);
        SelectedRule = null;
        Apply(_service.Snapshot());
        StatusText = removed ? $"已删除规则「{name}」。" : "失败：规则已不存在，请刷新。";
        return Task.CompletedTask;
    }

    /// <summary>批量启用 / 停用已勾选规则。</summary>
    /// <param name="enabled">是否启用。</param>
    public Task SetCheckedEnabledAsync(bool enabled)
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        if (_checked.Count == 0)
        {
            StatusText = "失败：请先勾选至少一条规则。";
            return Task.CompletedTask;
        }

        var changed = _service.SetRulesEnabled(_checked.ToList(), enabled);
        Apply(_service.Snapshot());
        StatusText = $"已{(enabled ? "启用" : "停用")} {changed} 条勾选规则。";
        return Task.CompletedTask;
    }

    /// <summary>批量删除已勾选规则。</summary>
    public Task RemoveCheckedAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        if (_checked.Count == 0)
        {
            StatusText = "失败：请先勾选至少一条规则。";
            return Task.CompletedTask;
        }

        var removed = _service.RemoveRules(_checked.ToList());
        _checked.Clear();
        SelectedRule = null;
        Apply(_service.Snapshot());
        StatusText = $"已删除 {removed} 条勾选规则。";
        return Task.CompletedTask;
    }

    /// <summary>导出转发器规则为 JSON（写入规则文本区）。</summary>
    public Task ExportRulesAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        RulesJson = _service.ExportRules(AutomationDomain.Forwarder);
        StatusText = $"已导出 {Rules.Count} 条规则 JSON。";
        return Task.CompletedTask;
    }

    /// <summary>从规则文本区导入 JSON 规则（追加到转发器域）。</summary>
    public Task ImportRulesAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        try
        {
            var added = _service.ImportRules(AutomationDomain.Forwarder, RulesJson);
            Apply(_service.Snapshot());
            StatusText = $"已导入 {added} 条规则。";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            ReportUnexpected(ex);
        }

        return Task.CompletedTask;
    }

    /// <summary>恢复转发器默认规则。</summary>
    public Task RestoreDefaultRulesAsync()
    {
        if (_service is null)
        {
            StatusText = "失败：自动化服务未装配。";
            return Task.CompletedTask;
        }

        _service.RestoreDefaultRules(AutomationDomain.Forwarder);
        _checked.Clear();
        SelectedRule = null;
        Apply(_service.Snapshot());
        StatusText = "已恢复转发器默认规则。";
        return Task.CompletedTask;
    }

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>视图层回写状态文本（内部使用）。</summary>
    internal void ReportStatus(string text) => StatusText = text;

    private void ToggleAll(bool selected)
    {
        if (selected)
        {
            foreach (var rule in Rules)
            {
                _checked.Add(rule.Id);
            }
        }
        else
        {
            _checked.Clear();
        }

        RefreshCheckState();
    }

    private void RefreshCheckState()
    {
        // 勾选状态变化后重建集合，让表格行重新生成勾选列。
        var keepId = _selectedRule?.Id;
        var items = Rules.ToList();
        Rules.Clear();
        foreach (var rule in items)
        {
            Rules.Add(rule);
        }

        SelectedRule = keepId is null ? null : Rules.FirstOrDefault(rule => rule.Id == keepId.Value);
        _allSelected = Rules.Count > 0 && Rules.All(rule => _checked.Contains(rule.Id));
        OnPropertyChanged(nameof(AllSelected));
        RulesSummary = $"{Rules.Count} 条规则（启用 {Rules.Count(static rule => rule.Enabled)}，勾选 {_checked.Count}）";
    }

    private bool TryParseBudget(out int concurrency, out int queueCapacity, out string? error)
    {
        concurrency = 0;
        queueCapacity = 0;
        error = null;
        if (!int.TryParse(ConcurrencyText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out concurrency)
            || concurrency < AutomationService.MinConcurrency
            || concurrency > AutomationService.MaxConcurrency)
        {
            error = $"并发数必须是 {AutomationService.MinConcurrency}–{AutomationService.MaxConcurrency} 的整数。";
            return false;
        }

        if (!int.TryParse(QueueCapacityText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out queueCapacity)
            || queueCapacity < 1
            || queueCapacity > AutomationService.MaxQueueCapacity)
        {
            error = $"队列上限必须是 1–{AutomationService.MaxQueueCapacity} 的整数。";
            return false;
        }

        return true;
    }

    private void Apply(AutomationSnapshot snapshot)
    {
        IsRunning = snapshot.ForwarderRunning;
        StateText = snapshot.ForwarderRunning
            ? $"运行中：{SafeTarget(snapshot.ForwarderTarget)}"
            : "未启动";
        OwnerText = $"当前接管域：{snapshot.OwnerLabel}";
        var stats = snapshot.ForwarderStats;
        StatsText = $"队列 {stats.Queued} · 已发 {stats.Sent} · 失败 {stats.Failed} · 丢弃 {stats.Dropped}{(stats.CircuitOpen ? " · 熔断中" : string.Empty)}";
        DroppedText = $"丢弃 {stats.Dropped}（队满 / 熔断 / 未启动）";

        var keepId = _selectedRule?.Id;
        var items = snapshot.ForwarderRules;
        _checked.RemoveWhere(id => !items.Any(rule => rule.Id == id));
        Rules.Clear();
        foreach (var rule in items)
        {
            Rules.Add(rule);
        }

        SelectedRule = keepId is null ? null : Rules.FirstOrDefault(rule => rule.Id == keepId.Value);
        _allSelected = Rules.Count > 0 && Rules.All(rule => _checked.Contains(rule.Id));
        OnPropertyChanged(nameof(AllSelected));
        RulesSummary = $"{Rules.Count} 条规则（启用 {Rules.Count(static rule => rule.Enabled)}，勾选 {_checked.Count}）";
        OnPropertyChanged(nameof(SelectedRuleText));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanStop));
    }

    private static string SafeTarget(string url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return url;
        }

        return uri.GetLeftPart(UriPartial.Authority);
    }
}

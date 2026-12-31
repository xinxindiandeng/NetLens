namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using NetLens.Kernel.Models;
using NetLens.Services.Rules;

/// <summary>规则面板的一个编辑字段（如 匹配条件 / 目标字段 / 重定向至）。</summary>
/// <param name="Label">字段名（用于按钮与失败原因）。</param>
/// <param name="Watermark">输入框占位提示（含示例）。</param>
internal sealed record RuleFieldSpec(string Label, string Watermark);

/// <summary>「添加」入口：按钮文案 + 预填到第一个字段的值。</summary>
/// <param name="Label">按钮文案。</param>
/// <param name="Preset">预填值（空 = 不预填）。</param>
internal sealed record RuleAddSpec(string Label, string Preset = "");

/// <summary>
/// 规则面板定义（UI 规范 §26.4.3 拦截器 / §26.4.4 修改器 / §26.4.7 回复器 / §26.4.9 重定向）：
/// <para>
/// 规则经 <see cref="RuleService"/> 落到 <c>IRuleStore</c>（保存 / 启停 / 排序 / 删除 / 热加载），
/// 并可在当前会话上试跑累计命中；转发侧「请求头改写 / 响应头改写 / 直接回包 / 断点拦截 / 连接目标改写」已接入代理链路（见各面板横幅），
/// 拦截器面板另有断点等待队列（放行 / 中止），范围与限制按面板如实说明。
/// </para>
/// </summary>
/// <param name="Adds">添加入口。</param>
/// <param name="TargetLabel">条件列的列名。</param>
/// <param name="Fields">编辑字段（名称另占一个输入框）。</param>
/// <param name="Pending">转发侧接线现状说明（中文：已生效范围 + 仍不生效的部分）。</param>
internal sealed record RuleShellSpec(
    IReadOnlyList<RuleAddSpec> Adds,
    string TargetLabel,
    IReadOnlyList<RuleFieldSpec> Fields,
    string Pending)
{
    /// <summary>按面板 Id 取定义；未登记的面板返回 <c>null</c>（仍走纯不可用页）。</summary>
    /// <param name="panelId">面板 Id。</param>
    public static RuleShellSpec? For(string panelId) => panelId switch
    {
        "intercept" => new RuleShellSpec(
            [new RuleAddSpec("添加规则")],
            "匹配条件",
            [new RuleFieldSpec("匹配条件", "请求路径正则，如 ^/api/")],
            "断点已接入代理：命中规则的明文 HTTP 请求与解密 HTTPS 的每个请求（按 Content-Length / chunked 分帧，keep-alive 逐请求生效）都会在转发前暂停，等下方「断点等待队列」放行或中止（5 分钟自动放行）；HTTP/2 解密分支与协议升级后不暂停，改正文不支持。"),
        "modifier" => new RuleShellSpec(
            [new RuleAddSpec("添加规则")],
            "修改内容",
            [
                new RuleFieldSpec("目标字段", "url / path / body / header:名称"),
                new RuleFieldSpec("操作", "替换 / 删除"),
                new RuleFieldSpec("值", "替换后的内容"),
            ],
            "转发侧改写已接入代理（HTTP/1.1 与解密后的 HTTPS 请求头 / 响应头，同主机且不改正文）；跨主机或改正文的规则会跳过并原样转发。"),
        "responder" => new RuleShellSpec(
            [new RuleAddSpec("添加规则")],
            "回发内容",
            [
                new RuleFieldSpec("匹配条件", "请求路径正则，如 ^/api/mock"),
                new RuleFieldSpec("回发内容", "回发的响应体"),
            ],
            "自动应答已接入代理：命中本规则时直接回发响应，不建立上游连接。"),
        "redirect" => new RuleShellSpec(
            [new RuleAddSpec("添加 TCP 重定向", "TCP"), new RuleAddSpec("添加 HTTP 重定向", "HTTP")],
            "重定向至",
            [
                new RuleFieldSpec("协议", "TCP / HTTP"),
                new RuleFieldSpec("原地址", "如 *.example.com:80"),
                new RuleFieldSpec("重定向至", "host:port 或 URL"),
            ],
            "连接目标改写已接入代理：命中规则的请求改连到「重定向至」（HTTP 转发与 CONNECT 隧道均生效，原 Host 头与 SNI 不变）；只改 TCP 目标，不改请求字节，也不做 https→http 协议降级。"),
        _ => null,
    };
}

/// <summary>规则面板里的一行：序号 / 勾选 / 名称 / 字段值 / 启用 / 命中 / 说明。</summary>
internal sealed class RuleRow : ObservableObject
{
    private int _number;
    private bool _selected;
    private bool _enabled;
    private long _hits;
    private string _note;

    /// <summary>用规则 Id 与表单内容构造一行。</summary>
    /// <param name="id">规则 Id（<see cref="Guid.Empty"/> 表示尚未保存的草稿）。</param>
    /// <param name="name">规则名（可为空 = 空规则）。</param>
    /// <param name="values">字段值（顺序同 <see cref="RuleShellSpec.Fields"/>）。</param>
    /// <param name="note">说明列文本。</param>
    /// <param name="priority">优先级（数值越大越先评估）。</param>
    public RuleRow(Guid id, string name, string[] values, string note, int priority = 0)
    {
        Id = id;
        Name = name;
        Values = values;
        _note = note;
        Priority = priority;
    }

    /// <summary>规则 Id（草稿为 <see cref="Guid.Empty"/>）。</summary>
    public Guid Id { get; private set; }

    /// <summary>优先级（数值越大越先评估）。</summary>
    public int Priority { get; private set; }

    /// <summary>序号（从 1 开始，随排序重排）。</summary>
    public int Number
    {
        get => _number;
        set
        {
            if (SetProperty(ref _number, value))
            {
                OnPropertyChanged(nameof(NumberText));
            }
        }
    }

    /// <summary>序号列文本。</summary>
    public string NumberText => _number.ToString(CultureInfo.InvariantCulture);

    /// <summary>是否被批量勾选（不改变启用态）。</summary>
    public bool Selected
    {
        get => _selected;
        set
        {
            if (SetProperty(ref _selected, value))
            {
                OnPropertyChanged(nameof(SelectedMark));
            }
        }
    }

    /// <summary>勾选列文本。</summary>
    public string SelectedMark => _selected ? "✓" : "·";

    /// <summary>规则名。</summary>
    public string Name { get; private set; }

    /// <summary>字段值。</summary>
    public IReadOnlyList<string> Values { get; private set; }

    /// <summary>条件列文本（字段值用「 · 」拼接）。</summary>
    public string Target => string.Join(" · ", Values.Where(value => value.Length > 0));

    /// <summary>是否启用（空规则不可启用）。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (SetProperty(ref _enabled, value))
            {
                OnPropertyChanged(nameof(EnabledText));
            }
        }
    }

    /// <summary>启用列文本。</summary>
    public string EnabledText => _enabled ? "启用" : "停用";

    /// <summary>累计命中次数（来自试跑）。</summary>
    public long Hits
    {
        get => _hits;
        set
        {
            if (SetProperty(ref _hits, value))
            {
                OnPropertyChanged(nameof(HitsText));
            }
        }
    }

    /// <summary>命中列文本。</summary>
    public string HitsText => _hits.ToString(CultureInfo.InvariantCulture);

    /// <summary>是否满足启用条件：名称与每个字段都非空（空规则不可启用）。</summary>
    public bool CanEnable => Name.Length > 0 && Values.All(value => value.Length > 0);

    /// <summary>说明列文本。</summary>
    public string Note
    {
        get => _note;
        private set => SetProperty(ref _note, value);
    }

    /// <summary>用表单内容更新本行（保留 Id 与优先级）。</summary>
    /// <param name="name">规则名。</param>
    /// <param name="values">字段值。</param>
    public void Update(string name, string[] values)
    {
        Name = name;
        Values = values;
        Note = "已保存";
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Target));
        OnPropertyChanged(nameof(CanEnable));
    }

    /// <summary>保存成功后回填服务分配的 Id 并标记为已保存。</summary>
    /// <param name="id">规则 Id。</param>
    /// <param name="priority">优先级。</param>
    public void MarkSaved(Guid id, int priority)
    {
        Id = id;
        Priority = priority;
        Note = "已保存";
    }

    /// <summary>调整优先级。</summary>
    /// <param name="priority">新优先级。</param>
    public void SetPriority(int priority) => Priority = priority;
}

/// <summary>
/// 规则面板（§26.4.3 / §26.4.4 / §26.4.7 / §26.4.9）：规则经 <see cref="RuleService"/> 落到真实规则存储——
/// 新增 / 编辑 / 勾选 / 启停 / 上下移 / 删除 / 热加载，另可在当前会话上试跑刷新命中列；
/// 顶部横幅按面板如实说明转发侧哪些已生效、哪些仍不生效，不伪造已生效。
/// </summary>
internal sealed class RuleShellPanel
{
    private readonly RuleShellSpec _spec;
    private readonly string _panelId;
    private readonly RuleService _rules;
    private readonly Func<long?> _sessionId;
    private readonly Func<long, CancellationToken, Task<IReadOnlyList<Exchange>>> _loadExchanges;
    private readonly ObservableCollection<RuleRow> _rows = [];
    private readonly StackPanel _queueRows = new() { Spacing = 4 };
    private readonly TextBox _name;
    private readonly List<TextBox> _fields = [];
    private readonly TextBlock _reason;
    private readonly TextBlock _status;
    private RuleRow? _editing;

    /// <summary>构建规则面板。</summary>
    /// <param name="spec">面板定义。</param>
    /// <param name="panelId">面板 Id（同时作为规则标签）。</param>
    /// <param name="rules">规则服务（真实存储与试跑）。</param>
    /// <param name="sessionId">当前会话 Id（试跑用，可为空）。</param>
    /// <param name="loadExchanges">按会话加载 HTTP 事务（试跑用）。</param>
    /// <param name="retry">「重试」动作（重新激活面板，门控可能已变）。</param>
    public RuleShellPanel(
        RuleShellSpec spec,
        string panelId,
        RuleService rules,
        Func<long?> sessionId,
        Func<long, CancellationToken, Task<IReadOnlyList<Exchange>>> loadExchanges,
        Action retry)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(sessionId);
        ArgumentNullException.ThrowIfNull(loadExchanges);
        ArgumentNullException.ThrowIfNull(retry);
        _spec = spec;
        _panelId = panelId;
        _rules = rules;
        _sessionId = sessionId;
        _loadExchanges = loadExchanges;
        var palette = Ui.P;

        _reason = Ui.Text(string.Empty, 10.5, palette.Muted);
        _reason.TextWrapping = TextWrapping.Wrap;
        var reasonLine = Ui.HStack(8);
        reasonLine.Children.Add(_reason);
        reasonLine.Children.Add(Ui.Clickable(
            Ui.Text("重试", 10.5, palette.Accent, FontWeight.SemiBold),
            retry,
            padding: new Thickness(8, 2, 8, 2)));
        var banner = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 7, 10, 7),
            Child = reasonLine,
        };

        _name = Ui.Input(watermark: "规则名");
        _name.Width = 150;
        var form = Ui.HStack(6);
        form.Children.Add(_name);
        foreach (var field in spec.Fields)
        {
            var box = Ui.Input(watermark: $"{field.Label}（{field.Watermark}）");
            box.Width = 190;
            _fields.Add(box);
            form.Children.Add(box);
        }

        var actions = Ui.HStack(6);
        actions.Children.Add(Button("保存", SaveAsync, accent: true));
        actions.Children.Add(Button("清空表单", () =>
        {
            ResetForm();
            return Task.CompletedTask;
        }));
        foreach (var add in spec.Adds)
        {
            actions.Children.Add(Button(add.Label, () =>
            {
                Add(add);
                return Task.CompletedTask;
            }));
        }

        actions.Children.Add(Button("全选", () =>
        {
            SelectAll(true);
            return Task.CompletedTask;
        }));
        actions.Children.Add(Button("全否", () =>
        {
            SelectAll(false);
            return Task.CompletedTask;
        }));
        actions.Children.Add(Button("启用", () => ToggleAsync(true)));
        actions.Children.Add(Button("停用", () => ToggleAsync(false)));
        actions.Children.Add(Button("删除", DeleteSelectedAsync));
        actions.Children.Add(Button("上移", () => MoveAsync(-1)));
        actions.Children.Add(Button("下移", () => MoveAsync(1)));
        actions.Children.Add(Button("热加载", ReloadAsync));
        actions.Children.Add(Button("试跑当前会话", PreviewAsync));

        var table = Ui.TableList(
            BuildColumns(spec.TargetLabel),
            _rows,
            Select,
            "还没有规则",
            $"点「{spec.Adds[0].Label}」新建一条（空规则不可启用），选中后在上方填字段并点「保存」。",
            28);

        _status = Ui.Text("规则已接入规则存储；试跑只评估，不改真实流量。", 10.5, palette.Muted, ellipsis: true);

        // F251 断点：只有拦截器面板需要等待队列；命中断点后请求会挂在代理里，没有这里就只能等 5 分钟超时。
        var queueBox = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(10, 6, 10, 6),
            Child = _queueRows,
            IsVisible = false,
        };
        var hasQueue = _panelId == "intercept";
        if (hasQueue)
        {
            // ponytail: 1.5s 轮询断点快照（内存列表），面板不可见时直接跳过；将来接入断点事件推送可替换。
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
            timer.Tick += (_, _) =>
            {
                if (Root is { IsEffectivelyVisible: true })
                {
                    RefreshQueue(queueBox);
                }
            };
            timer.Start();
        }

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions(hasQueue ? "Auto,Auto,Auto,Auto,*,Auto" : "Auto,Auto,Auto,*,Auto"),
            RowSpacing = 8,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(banner);
        Grid.SetRow(form, 1);
        root.Children.Add(form);
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);
        if (hasQueue)
        {
            Grid.SetRow(queueBox, 3);
            root.Children.Add(queueBox);
        }

        Grid.SetRow(table, hasQueue ? 4 : 3);
        root.Children.Add(table);
        Grid.SetRow(_status, hasQueue ? 5 : 4);
        root.Children.Add(_status);
        Root = root;

        Load();
        if (hasQueue)
        {
            RefreshQueue(queueBox);
        }
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>写入当前门控原因（门控可能随选中 / 配置变化）。</summary>
    /// <param name="reason">不可用原因（中文）。</param>
    public void SetReason(string reason) =>
        _reason.Text = reason.Length == 0 ? _spec.Pending : $"{reason} {_spec.Pending}";

    private Border Button(string label, Func<Task> action, bool accent = false)
    {
        var palette = Ui.P;
        return Ui.Clickable(
            Ui.Text(label, 10.5, accent ? palette.AccentFg : palette.Muted, accent ? FontWeight.SemiBold : FontWeight.Normal),
            () => _ = RunAsync(action),
            bg: accent ? palette.Accent : null,
            hover: accent ? palette.Accent : null,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4));
    }

    private async Task RunAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            Status($"失败：{ex.Message}", failed: true);
        }
    }

    /// <summary>刷新断点等待队列：每项给「放行」（无修改）/「中止」两个动作，队列为空时整条隐藏。</summary>
    private void RefreshQueue(Border queueBox)
    {
        var active = _rules.ActiveBreakpoints;
        queueBox.IsVisible = active.Count > 0;
        _queueRows.Children.Clear();
        foreach (var session in active)
        {
            var waited = DateTimeOffset.UtcNow - session.PausedAt;
            var line = Ui.HStack(8);
            var label = Ui.Text(
                $"{session.Summary}（已等 {waited.TotalSeconds:F0}s，{session.AutoResumeAfter.TotalSeconds:F0}s 后自动放行）",
                10.5,
                Ui.P.Accent,
                mono: true,
                ellipsis: true);
            label.Width = 520;
            line.Children.Add(label);
            var pauseId = session.PauseId;
            line.Children.Add(Button("放行", () => DecisionAsync(pauseId, abort: false)));
            line.Children.Add(Button("中止", () => DecisionAsync(pauseId, abort: true)));
            _queueRows.Children.Add(line);
        }
    }

    private async Task DecisionAsync(Guid pauseId, bool abort)
    {
        if (abort)
        {
            await _rules.AbortAsync(pauseId, CancellationToken.None).ConfigureAwait(true);
            Status("已中止该断点请求：代理回 403，不再转发。");
        }
        else
        {
            await _rules.ResumeAsync(pauseId, null, CancellationToken.None).ConfigureAwait(true);
            Status("已放行该断点请求：代理按原请求转发。");
        }
    }

    private void Load()
    {        _rows.Clear();
        foreach (var rule in _rules.List().Where(rule => rule.Tags.Contains(_panelId, StringComparer.OrdinalIgnoreCase)))
        {
            var row = new RuleRow(rule.Id, rule.Name, RulePanelMapping.Describe(_panelId, rule), rule.Enabled ? "启用" : "停用", rule.Priority)
            {
                Enabled = rule.Enabled,
                Hits = _rules.HitCount(rule.Id),
            };
            _rows.Add(row);
        }

        Renumber();
    }

    private static IReadOnlyList<UiColumn<RuleRow>> BuildColumns(string targetLabel)
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<RuleRow>("#", new GridLength(34), row => Bind(nameof(RuleRow.NumberText), row, palette.Muted)),
            new UiColumn<RuleRow>("✓", new GridLength(26), row => Bind(nameof(RuleRow.SelectedMark), row, palette.Accent)),
            new UiColumn<RuleRow>("名称", new GridLength(1, GridUnitType.Star), row => Bind(nameof(RuleRow.Name), row, palette.Text)),
            new UiColumn<RuleRow>(targetLabel, new GridLength(2, GridUnitType.Star), row => Bind(nameof(RuleRow.Target), row, palette.Muted)),
            new UiColumn<RuleRow>("启用", new GridLength(52), row => Bind(nameof(RuleRow.EnabledText), row, palette.Muted)),
            new UiColumn<RuleRow>("命中", new GridLength(46), row => Bind(nameof(RuleRow.HitsText), row, palette.Accent)),
            new UiColumn<RuleRow>("说明", new GridLength(110), row => Bind(nameof(RuleRow.Note), row, palette.Muted)),
        ];

        static TextBlock Bind(string property, RuleRow row, IBrush brush)
        {
            var block = Ui.Text(string.Empty, 10.5, brush, mono: true, ellipsis: true);
            block.Bind(TextBlock.TextProperty, new Binding(property) { Source = row });
            return block;
        }
    }

    private void Add(RuleAddSpec add)
    {
        var values = new string[_spec.Fields.Count];
        if (values.Length > 0)
        {
            values[0] = add.Preset;
        }

        var row = new RuleRow(Guid.Empty, string.Empty, values, "草稿", NextPriority()) { Number = _rows.Count + 1 };
        _rows.Add(row);
        Select(row);
        Status($"已新增草稿：填好名称与{_spec.TargetLabel}后点「保存」（未保存不会进入规则存储）。");
    }

    private int NextPriority() => _rows.Count == 0 ? 100 : _rows.Max(static row => row.Priority) + 10;

    private void Select(RuleRow row)
    {
        _editing = row;
        _name.Text = row.Name;
        for (var index = 0; index < _fields.Count; index++)
        {
            _fields[index].Text = index < row.Values.Count ? row.Values[index] : string.Empty;
        }
    }

    private async Task SaveAsync()
    {
        var name = _name.Text?.Trim() ?? string.Empty;
        var values = _fields.Select(box => box.Text?.Trim() ?? string.Empty).ToArray();
        if (!RulePanelMapping.TryBuild(_panelId, _editing?.Id ?? Guid.Empty, name, values, _editing?.Priority ?? NextPriority(), out var rule, out var error))
        {
            Status($"失败：{error}", failed: true);
            return;
        }

        // 编辑既有规则保留启停状态；新建规则默认启用。
        rule = rule! with { Enabled = _editing?.Enabled ?? true };
        var result = await _rules.ValidateAndSaveAsync(rule, CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            Status($"失败：{result.Error!.Message}", failed: true);
            return;
        }

        if (_editing is null)
        {
            var row = new RuleRow(rule!.Id, rule.Name, values, "已保存", rule.Priority) { Number = _rows.Count + 1 };
            _rows.Add(row);
            _editing = row;
        }
        else
        {
            var index = _rows.IndexOf(_editing);
            var saved = new RuleRow(rule!.Id, rule.Name, values, "已保存", rule.Priority)
            {
                Number = _editing.Number,
                Enabled = _editing.Enabled,
                Hits = _editing.Hits,
            };
            _rows[index] = saved;
            _editing = saved;
        }

        Status($"已保存「{rule!.Name}」到规则存储：启停与排序立即生效。");
    }

    private void ResetForm()
    {
        _editing = null;
        _name.Text = string.Empty;
        foreach (var box in _fields)
        {
            box.Text = string.Empty;
        }

        Status("表单已清空：再保存会新增一条规则。");
    }

    private void SelectAll(bool selected)
    {
        if (_rows.Count == 0)
        {
            Status("失败：还没有规则可选。", failed: true);
            return;
        }

        foreach (var row in _rows)
        {
            row.Selected = selected;
        }

        Status(selected ? $"已勾选 {_rows.Count.ToString(CultureInfo.InvariantCulture)} 条规则" : "已取消全部勾选");
    }

    private async Task ToggleAsync(bool enabled)
    {
        var targets = _rows.Where(row => row.Selected).ToList();
        if (targets.Count == 0)
        {
            Status("失败：先勾选规则（「全选」可一次勾上）。", failed: true);
            return;
        }

        var blocked = 0;
        var failed = 0;
        foreach (var row in targets)
        {
            // 空规则不可启用（§26.4.3 / §26.4.9）：名称或任一字段为空即拒绝，启用态保持不变
            if (enabled && !row.CanEnable)
            {
                blocked++;
                continue;
            }

            if (row.Id == Guid.Empty)
            {
                blocked++;
                continue;
            }

            var result = await _rules.SetEnabledAsync(row.Id, enabled, CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                row.Enabled = enabled;
            }
            else
            {
                failed++;
            }
        }

        Status(
            $"已{(enabled ? "启用" : "停用")} {targets.Count - blocked - failed} 条；{blocked} 条未保存或不完整被拒绝，{failed} 条保存失败。",
            failed: blocked > 0 || failed > 0);
    }

    private async Task DeleteSelectedAsync()
    {
        var targets = _rows.Where(row => row.Selected).ToList();
        if (targets.Count == 0)
        {
            Status("失败：先勾选要删除的规则。", failed: true);
            return;
        }

        var failed = 0;
        foreach (var row in targets)
        {
            if (row.Id != Guid.Empty)
            {
                var result = await _rules.DeleteAsync(row.Id, CancellationToken.None).ConfigureAwait(true);
                failed += result.IsSuccess ? 0 : 1;
            }

            _rows.Remove(row);
            if (ReferenceEquals(_editing, row))
            {
                _editing = null;
            }
        }

        Renumber();
        Status(failed == 0 ? $"已删除 {targets.Count.ToString(CultureInfo.InvariantCulture)} 条规则" : $"已删除，其中 {failed.ToString(CultureInfo.InvariantCulture)} 条服务端删除失败", failed: failed > 0);
    }

    private async Task MoveAsync(int delta)
    {
        var row = _editing ?? _rows.FirstOrDefault(candidate => candidate.Selected);
        if (row is null)
        {
            Status("失败：先选中（或勾选）要调整顺序的规则。", failed: true);
            return;
        }

        var from = _rows.IndexOf(row);
        var to = from + delta;
        if (from < 0 || to < 0 || to >= _rows.Count)
        {
            Status(delta < 0 ? "已是第一条，无法上移。" : "已是最后一条，无法下移。", failed: true);
            return;
        }

        _rows.Move(from, to);
        Renumber();

        // 顺序即优先级：按当前行序重排（自上而下 1000、990…），已保存的规则逐条回写
        for (var index = 0; index < _rows.Count; index++)
        {
            var item = _rows[index];
            var priority = 1000 - (index * 10);
            if (item.Priority == priority || item.Id == Guid.Empty)
            {
                item.SetPriority(priority);
                continue;
            }

            if (!RulePanelMapping.TryBuild(_panelId, item.Id, item.Name, item.Values.ToArray(), priority, out var rule, out _))
            {
                continue;
            }

            // 编辑既有规则保留启停状态；新建规则默认启用。
        rule = rule! with { Enabled = _editing?.Enabled ?? true };
        var result = await _rules.ValidateAndSaveAsync(rule, CancellationToken.None).ConfigureAwait(true);
            if (result.IsSuccess)
            {
                item.SetPriority(priority);
            }
        }

        Status($"已{(delta < 0 ? "上移" : "下移")}「{row.Name}」到第 {(to + 1).ToString(CultureInfo.InvariantCulture)} 条");
    }

    private async Task ReloadAsync()
    {
        var result = await _rules.ReloadAsync(CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess)
        {
            Status($"失败：热加载失败（{result.Error!.Message}）。", failed: true);
            return;
        }

        Load();
        Status("已热加载规则存储（内存实现为空操作，规则表已按存储快照刷新）。");
    }

    private async Task PreviewAsync()
    {
        if (_sessionId() is not { } sessionId)
        {
            Status("失败：先在会话管理里选中一条会话，再试跑。", failed: true);
            return;
        }

        var exchanges = await _loadExchanges(sessionId, CancellationToken.None).ConfigureAwait(true);
        if (exchanges.Count == 0)
        {
            Status($"失败：会话 {sessionId.ToString(CultureInfo.InvariantCulture)} 没有可试跑的 HTTP 事务。", failed: true);
            return;
        }

        var contexts = exchanges
            .Select(static exchange => new HttpExchangeContext(exchange.Id, null, null, exchange.Request, exchange.Response))
            .ToList();
        var report = await _rules.PreviewAsync(contexts, CancellationToken.None).ConfigureAwait(true);
        foreach (var row in _rows.Where(row => row.Id != Guid.Empty))
        {
            row.Hits = _rules.HitCount(row.Id);
        }

        Status(RulePanelMapping.DescribeReport(report), failed: !report.IsAvailable);
    }

    private void Renumber()
    {
        for (var index = 0; index < _rows.Count; index++)
        {
            _rows[index].Number = index + 1;
        }
    }

    private void Status(string text, bool failed = false)
    {
        _status.Text = text;
        _status.Foreground = failed ? Ui.P.BadFg : Ui.P.Muted;
    }
}

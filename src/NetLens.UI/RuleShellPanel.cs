namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;

/// <summary>规则壳的一个编辑字段（如 匹配条件 / 目标字段 / 重定向至）。</summary>
/// <param name="Label">字段名（用于按钮与失败原因）。</param>
/// <param name="Watermark">输入框占位提示（含示例）。</param>
internal sealed record RuleFieldSpec(string Label, string Watermark);

/// <summary>「添加」入口：按钮文案 + 预填到第一个字段的值。</summary>
/// <param name="Label">按钮文案。</param>
/// <param name="Preset">预填值（空 = 不预填）。</param>
internal sealed record RuleAddSpec(string Label, string Preset = "");

/// <summary>
/// 规则面板壳定义（UI 规范 §26.4.3 拦截器 / §26.4.4 修改器 / §26.4.7 回复器 / §26.4.9 重定向）：
/// 规则引擎未接线时，规则仍可增删 / 编辑 / 启停 / 排序，只是不生效。
/// </summary>
/// <param name="Adds">添加入口。</param>
/// <param name="TargetLabel">条件列的列名。</param>
/// <param name="Fields">编辑字段（名称另占一个输入框）。</param>
/// <param name="Pending">未接线的依赖说明（中文）。</param>
internal sealed record RuleShellSpec(
    IReadOnlyList<RuleAddSpec> Adds,
    string TargetLabel,
    IReadOnlyList<RuleFieldSpec> Fields,
    string Pending)
{
    /// <summary>按面板 Id 取壳定义；未登记的面板返回 <c>null</c>（仍走纯不可用页）。</summary>
    /// <param name="panelId">面板 Id。</param>
    public static RuleShellSpec? For(string panelId) => panelId switch
    {
        "intercept" => new RuleShellSpec(
            [new RuleAddSpec("添加规则")],
            "匹配条件",
            [new RuleFieldSpec("匹配条件", "如 tcp.port == 443")],
            "断点规则与队列（M21 Automation：`ManageInterceptRulesUseCase` / `IBreakpointController`）未接线，规则停在本地草稿，不会真的拦包。"),
        "modifier" => new RuleShellSpec(
            [new RuleAddSpec("添加规则")],
            "修改内容",
            [
                new RuleFieldSpec("目标字段", "如 http.host / payload"),
                new RuleFieldSpec("操作", "替换 / 插入 / 删除 / 正则"),
                new RuleFieldSpec("值", "替换或插入的内容"),
            ],
            "改写引擎（`ManageModifierRulesUseCase` / `ModificationEngine`）未接线，规则不会作用于转发流量，也无法干跑预览。"),
        "responder" => new RuleShellSpec(
            [new RuleAddSpec("添加规则")],
            "回发内容",
            [
                new RuleFieldSpec("匹配条件", "如 http.request.uri == \"/api\""),
                new RuleFieldSpec("回发内容", "响应体或引用包"),
            ],
            "回复器（`ResponderRuleStore` / `ResponderEngine`）未接线，规则不会自动回发，频率限制也不生效。"),
        "redirect" => new RuleShellSpec(
            [new RuleAddSpec("添加 TCP 重定向", "TCP"), new RuleAddSpec("添加 HTTP 重定向", "HTTP")],
            "重定向至",
            [
                new RuleFieldSpec("协议", "TCP / HTTP"),
                new RuleFieldSpec("原地址", "支持 * 通配，如 *.example.com:80"),
                new RuleFieldSpec("重定向至", "host:port 或 URL"),
            ],
            "重定向阶段（`RedirectRuleStore` / `RedirectStage`）未接线，规则不会改写目标地址，命中计数也不可用。"),
        _ => null,
    };
}

/// <summary>规则壳里的一行：序号 / 勾选 / 名称 / 字段值 / 启用 / 说明。</summary>
internal sealed class RuleRow : ObservableObject
{
    private int _number;
    private bool _selected;
    private bool _enabled;
    private string _name;
    private string[] _values;
    private string _note;

    /// <summary>用名称与字段值构造一行。</summary>
    /// <param name="name">规则名（可为空 = 空规则）。</param>
    /// <param name="values">字段值（顺序同 <see cref="RuleShellSpec.Fields"/>）。</param>
    /// <param name="note">说明列文本。</param>
    public RuleRow(string name, string[] values, string note)
    {
        _name = name;
        _values = values;
        _note = note;
    }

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
    public string Name => _name;

    /// <summary>字段值。</summary>
    public IReadOnlyList<string> Values => _values;

    /// <summary>条件列文本（字段值用「 · 」拼接）。</summary>
    public string Target => string.Join(" · ", _values.Where(value => value.Length > 0));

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

    /// <summary>是否满足启用条件：名称与每个字段都非空（空规则不可启用）。</summary>
    public bool CanEnable => _name.Length > 0 && _values.All(value => value.Length > 0);

    /// <summary>说明列文本。</summary>
    public string Note
    {
        get => _note;
        private set => SetProperty(ref _note, value);
    }

    /// <summary>用表单内容更新本行。</summary>
    /// <param name="name">规则名。</param>
    /// <param name="values">字段值。</param>
    public void Update(string name, string[] values)
    {
        _name = name;
        _values = values;
        Note = "本地草稿 · 未接线";
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(Target));
    }
}

/// <summary>
/// 规则面板壳（§26.4.3 / §26.4.4 / §26.4.7 / §26.4.9）：规则引擎未接线时先把「可操作」的部分做出来——
/// 增删、勾选、启用停用、上下移、字段填写与本地必填校验，全部只在内存里；
/// 顶部保留不可用横幅说明缺什么（W6），不伪造已生效。
/// </summary>
internal sealed class RuleShellPanel
{
    private readonly RuleShellSpec _spec;
    private readonly ObservableCollection<RuleRow> _rows = [];
    private readonly TextBox _name;
    private readonly List<TextBox> _fields = [];
    private readonly TextBlock _reason;
    private readonly TextBlock _status;
    private RuleRow? _editing;

    /// <summary>构建规则壳。</summary>
    /// <param name="spec">壳定义。</param>
    /// <param name="retry">「重试」动作（重新激活面板，门控可能已变）。</param>
    public RuleShellPanel(RuleShellSpec spec, Action retry)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(retry);
        _spec = spec;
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
        _name.Width = 170;
        var form = Ui.HStack(6);
        form.Children.Add(_name);
        foreach (var field in spec.Fields)
        {
            var box = Ui.Input(watermark: $"{field.Label}（{field.Watermark}）");
            box.Width = 210;
            _fields.Add(box);
            form.Children.Add(box);
        }

        var actions = Ui.HStack(6);
        actions.Children.Add(Ui.Clickable(
            Ui.Text("保存", 10.5, palette.AccentFg, FontWeight.SemiBold),
            Save,
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        actions.Children.Add(Ui.Clickable(
            Ui.Text("清空表单", 10.5, palette.Muted),
            ResetForm,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        foreach (var add in spec.Adds)
        {
            actions.Children.Add(Ui.Clickable(
                Ui.Text(add.Label, 10.5, palette.Text),
                () => Add(add),
                border: palette.Border,
                radius: 4,
                padding: new Thickness(10, 4, 10, 4)));
        }

        foreach (var (label, action) in new (string, Action)[]
        {
            ("全选", () => SelectAll(true)),
            ("全否", () => SelectAll(false)),
            ("启用", () => Toggle(true)),
            ("停用", () => Toggle(false)),
            ("删除", DeleteSelected),
            ("上移", () => Move(-1)),
            ("下移", () => Move(1)),
        })
        {
            actions.Children.Add(Ui.Clickable(
                Ui.Text(label, 10.5, palette.Muted),
                action,
                radius: 4,
                padding: new Thickness(10, 4, 10, 4)));
        }

        var table = Ui.TableList(
            BuildColumns(spec.TargetLabel),
            _rows,
            Select,
            "还没有规则",
            $"点「{spec.Adds[0].Label}」新建一条（空规则不可启用），选中后在上方填字段并点「保存」。",
            28);

        _status = Ui.Text($"规则引擎未接线：可以先把规则写在这里，不会生效。", 10.5, palette.Muted, ellipsis: true);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto"),
            RowSpacing = 8,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(banner);
        Grid.SetRow(form, 1);
        root.Children.Add(form);
        Grid.SetRow(actions, 2);
        root.Children.Add(actions);
        Grid.SetRow(table, 3);
        root.Children.Add(table);
        Grid.SetRow(_status, 4);
        root.Children.Add(_status);
        Root = root;
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>写入当前门控原因（门控可能随选中 / 配置变化）。</summary>
    /// <param name="reason">不可用原因（中文）。</param>
    public void SetReason(string reason) => _reason.Text = $"{reason} {_spec.Pending}";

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
            new UiColumn<RuleRow>("说明", new GridLength(130), row => Bind(nameof(RuleRow.Note), row, palette.Muted)),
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

        var row = new RuleRow(string.Empty, values, "空规则 · 未接线") { Number = _rows.Count + 1 };
        _rows.Add(row);
        Select(row);
        Status($"已新增空白规则（{add.Label}）：填好名称与{_spec.TargetLabel}后点「保存」。");
    }

    private void Select(RuleRow row)
    {
        _editing = row;
        _name.Text = row.Name;
        for (var index = 0; index < _fields.Count; index++)
        {
            _fields[index].Text = index < row.Values.Count ? row.Values[index] : string.Empty;
        }
    }

    private void Save()
    {
        var name = _name.Text?.Trim() ?? string.Empty;
        if (name.Length == 0)
        {
            Status("失败：规则名不能为空。", failed: true);
            return;
        }

        var values = _fields.Select(box => box.Text?.Trim() ?? string.Empty).ToArray();
        var missing = _spec.Fields
            .Where((field, index) => values[index].Length == 0)
            .Select(field => field.Label)
            .ToList();
        if (missing.Count > 0)
        {
            Status($"失败：{string.Join(" / ", missing)} 不能为空。", failed: true);
            return;
        }

        if (_editing is null)
        {
            var row = new RuleRow(name, values, "已保存 · 未接线") { Number = _rows.Count + 1 };
            _rows.Add(row);
            _editing = row;
        }
        else
        {
            _editing.Update(name, values);
        }

        Status($"已保存「{name}」：规则引擎未接线，暂不会生效。");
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

    private void Toggle(bool enabled)
    {
        var targets = _rows.Where(row => row.Selected).ToList();
        if (targets.Count == 0)
        {
            Status("失败：先勾选规则（「全选」可一次勾上）。", failed: true);
            return;
        }

        var blocked = 0;
        foreach (var row in targets)
        {
            // 空规则不可启用（§26.4.3 / §26.4.9）：名称或任一字段为空即拒绝，启用态保持不变
            if (enabled && !row.CanEnable)
            {
                blocked++;
                continue;
            }

            row.Enabled = enabled;
        }

        var done = targets.Count - blocked;
        Status(
            blocked == 0
                ? $"已{(enabled ? "启用" : "停用")} {done.ToString(CultureInfo.InvariantCulture)} 条规则（未接线，不影响流量）"
                : $"已{(enabled ? "启用" : "停用")} {done.ToString(CultureInfo.InvariantCulture)} 条，{blocked.ToString(CultureInfo.InvariantCulture)} 条因名称或{_spec.TargetLabel}为空被拒绝",
            failed: blocked > 0);
    }

    private void DeleteSelected()
    {
        var targets = _rows.Where(row => row.Selected).ToList();
        if (targets.Count == 0)
        {
            Status("失败：先勾选要删除的规则。", failed: true);
            return;
        }

        foreach (var row in targets)
        {
            _rows.Remove(row);
            if (ReferenceEquals(_editing, row))
            {
                _editing = null;
            }
        }

        Renumber();
        Status($"已删除 {targets.Count.ToString(CultureInfo.InvariantCulture)} 条规则");
    }

    private void Move(int delta)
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
        Status($"已{(delta < 0 ? "上移" : "下移")}「{row.Name}」到第 {(to + 1).ToString(CultureInfo.InvariantCulture)} 条");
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

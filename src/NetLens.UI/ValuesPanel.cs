namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Services.Values;
using NetLens.UI.Services;

/// <summary>值的来源（UI 规范 §26.4.8：从封包取值 / 添加简单值 / 添加表达式）。</summary>
internal enum ValueSource
{
    /// <summary>从当前封包按偏移 + 长度 + 类型取值。</summary>
    Packet,

    /// <summary>简单值：直接输入内容，按类型解析。</summary>
    Literal,

    /// <summary>表达式：白名单函数 + <c>{引用}</c>。</summary>
    Expression,
}

/// <summary>取值器里的一行值：值定义 + 最近一次求值结果。</summary>
internal sealed class PacketValueEntry : ObservableObject
{
    private ValueItem _item;
    private string _category;
    private string _result = "—";
    private bool _failed;

    /// <summary>用值定义构造一行。</summary>
    /// <param name="item">值定义。</param>
    /// <param name="category">归属分类（空 = 未分类）。</param>
    public PacketValueEntry(ValueItem item, string category = "")
    {
        _item = item;
        _category = category;
    }

    /// <summary>值定义（提交新参数时整体替换）。</summary>
    public ValueItem Item => _item;

    /// <summary>归属分类（空 = 未分类）。</summary>
    public string Category => _category;

    /// <summary>分类列文本。</summary>
    public string CategoryText => string.IsNullOrEmpty(_category) ? "未分类" : _category;

    /// <summary>值名称。</summary>
    public string Name => _item.Name;

    /// <summary>来源列文本。</summary>
    public string SourceLabel => _item switch
    {
        PacketValueItem => "封包",
        LiteralValueItem => "简单值",
        _ => "表达式",
    };

    /// <summary>类型列文本（表达式恒为文本）。</summary>
    public string KindLabel => _item switch
    {
        PacketValueItem packet => PacketValueReader.KindLabel(packet.Kind),
        LiteralValueItem literal => PacketValueReader.KindLabel(literal.Kind),
        _ => "文本",
    };

    /// <summary>偏移列文本（非封包来源显示「—」）。</summary>
    public string OffsetText => _item is PacketValueItem packet
        ? packet.Offset.ToString(CultureInfo.InvariantCulture)
        : "—";

    /// <summary>长度列文本。</summary>
    public string LengthText => _item is PacketValueItem packet
        ? packet.Length.ToString(CultureInfo.InvariantCulture)
        : "—";

    /// <summary>最近一次求值结果（失败时为中文原因）。</summary>
    public string Result
    {
        get => _result;
        private set
        {
            if (SetProperty(ref _result, value))
            {
                OnPropertyChanged(nameof(ResultBrush));
            }
        }
    }

    /// <summary>结果是否来自失败（决定结果列颜色）。</summary>
    public bool Failed
    {
        get => _failed;
        private set
        {
            if (SetProperty(ref _failed, value))
            {
                OnPropertyChanged(nameof(ResultBrush));
            }
        }
    }

    /// <summary>结果列颜色：失败转危险色。</summary>
    public IBrush ResultBrush => _failed ? Ui.P.BadFg : Ui.P.Text;

    /// <summary>复制文本（数值 / 文本 / Hex 原文；失败时为空）。</summary>
    public string CopyText { get; private set; } = string.Empty;

    /// <summary>替换值定义（同名再次提交时换参数，不换行位置）。</summary>
    /// <param name="item">新值定义。</param>
    public void Replace(ValueItem item)
    {
        _item = item;
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(SourceLabel));
        OnPropertyChanged(nameof(KindLabel));
        OnPropertyChanged(nameof(OffsetText));
        OnPropertyChanged(nameof(LengthText));
    }

    /// <summary>换分类（删除分类时其下值移入未分类）。</summary>
    /// <param name="category">新分类（空 = 未分类）。</param>
    public void SetCategory(string category)
    {
        _category = category ?? string.Empty;
        OnPropertyChanged(nameof(Category));
        OnPropertyChanged(nameof(CategoryText));
    }

    /// <summary>写入一次成功求值。</summary>
    /// <param name="read">求值结果。</param>
    public void Apply(PacketValueRead read)
    {
        CopyText = read.CopyText;
        Result = read.Display;
        Failed = false;
    }

    /// <summary>写入失败原因（行内提示，保留该行便于改参数后重算）。</summary>
    /// <param name="reason">中文原因。</param>
    public void Fail(string reason)
    {
        CopyText = string.Empty;
        Result = reason;
        Failed = true;
    }
}

/// <summary>
/// 取值器面板（UI 规范 §26.4.8）：从封包取值 / 添加简单值 / 添加表达式，删除值、刷新（全部重算）、
/// 复制取值结果、值分类管理与方案导入 / 导出。
/// 表达式走白名单函数 + <c>{引用}</c>，循环引用只让该行标错、不影响其它值。
/// </summary>
internal sealed class ValuesPanel
{
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    private readonly Func<Task<string?>> _loadHex;
    private readonly ObservableCollection<PacketValueEntry> _entries = [];
    private readonly List<string> _categories = [];
    private readonly TextBox _name;
    private readonly TextBox _offset;
    private readonly TextBox _length;
    private readonly TextBox _content;
    private readonly TextBox _categoryInput;
    private readonly TextBlock _status;
    private readonly StackPanel _sourceRow = new() { Spacing = 4, Orientation = Orientation.Horizontal };
    private readonly StackPanel _kindRow = new() { Spacing = 4, Orientation = Orientation.Horizontal };
    private readonly StackPanel _categoryRow = new() { Spacing = 4, Orientation = Orientation.Horizontal };
    private readonly Border _submit;
    private ValueSource _source = ValueSource.Packet;
    private PacketValueKind _kind = PacketValueKind.Integer;
    private string _category = string.Empty;

    /// <summary>构建取值器面板。</summary>
    /// <param name="host">宿主窗口（复制 / 异常兜底）。</param>
    /// <param name="ui">界面服务（文件选择 / 通知）。</param>
    /// <param name="loadHex">取当前选中封包的 Hex 文本（无选中返回 <c>null</c>）。</param>
    public ValuesPanel(MainWindow host, UiServices ui, Func<Task<string?>> loadHex)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(loadHex);
        _host = host;
        _ui = ui;
        _loadHex = loadHex;
        var palette = Ui.P;

        var header = Ui.HStack(8);
        header.Children.Add(Ui.Icon("cube", 14, palette.Text));
        header.Children.Add(Ui.Text("取值器", 12, palette.Text, FontWeight.SemiBold));
        header.Children.Add(Ui.Text(
            "从封包取值 / 简单值 / 表达式（白名单函数 + {引用}），多字节数值按网络序解释",
            10,
            palette.Muted,
            ellipsis: true));

        _name = Ui.Input(watermark: "值名称（留空自动命名）");
        _name.Width = 200;

        var sourceLabel = Ui.Text("来源", 10.5, palette.Muted);
        var sourceLine = Ui.HStack(6);
        sourceLine.Children.Add(_name);
        sourceLine.Children.Add(sourceLabel);
        sourceLine.Children.Add(_sourceRow);

        _categoryInput = Ui.Input(watermark: "新分类名");
        _categoryInput.Width = 110;
        var categoryLine = Ui.HStack(6);
        categoryLine.Children.Add(Ui.Text("分类", 10.5, palette.Muted));
        categoryLine.Children.Add(_categoryRow);
        categoryLine.Children.Add(_categoryInput);
        categoryLine.Children.Add(Ui.Clickable(
            Ui.Text("新增分类", 10.5, palette.Text),
            AddCategory,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        categoryLine.Children.Add(Ui.Clickable(
            Ui.Text("删除分类", 10.5, palette.Muted),
            RemoveCategory,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        categoryLine.Children.Add(Ui.Clickable(
            Ui.Text("导入…", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(ImportAsync),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        categoryLine.Children.Add(Ui.Clickable(
            Ui.Text("导出…", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(ExportAsync),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));

        _offset = Ui.Input("0", "偏移（字节）", mono: true);
        _offset.Width = 96;
        _length = Ui.Input("4", "长度（字节）", mono: true);
        _length.Width = 96;
        _content = Ui.Input(watermark: "内容 / 表达式");
        _content.MinWidth = 260;

        _submit = Ui.Clickable(
            Ui.Text("从当前包取值", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(SubmitAsync),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4));

        var form = Ui.HStack(6);
        form.Children.Add(_kindRow);
        form.Children.Add(_offset);
        form.Children.Add(_length);
        form.Children.Add(_content);
        form.Children.Add(_submit);
        form.Children.Add(Ui.Clickable(
            Ui.Text("全部重算", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(RecalculateAsync),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        form.Children.Add(Ui.Clickable(
            Ui.Text("清空列表", 10.5, palette.Muted),
            Clear,
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));

        var table = Ui.TableList(
            BuildColumns(),
            _entries,
            entry => Status($"已选中「{entry.Name}」· 右键可复制结果或删除"),
            "值清单为空",
            "选来源后填参数点「从当前包取值 / 求值」；封包来源需先在「详情」或「封包」面板选中一个封包。",
            28,
            contextMenu: (entry, anchor) => ContextMenuView.ShowActionsAsync(
                anchor,
                [
                    ("复制结果", () => { _ = _host.RunSafeAsync(() => CopyAsync(entry)); }),
                    ("删除", () => _entries.Remove(entry)),
                ]));

        _status = Ui.Text("取值器就绪：选来源后填参数；封包来源需先选中一个封包。", 10.5, palette.Muted, ellipsis: true);

        var root = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*,Auto"),
            RowSpacing = 8,
            Margin = new Thickness(12, 10, 12, 10),
        };
        root.Children.Add(header);
        Grid.SetRow(sourceLine, 1);
        root.Children.Add(sourceLine);
        Grid.SetRow(categoryLine, 2);
        root.Children.Add(categoryLine);
        Grid.SetRow(form, 3);
        root.Children.Add(form);
        Grid.SetRow(table, 4);
        root.Children.Add(table);
        Grid.SetRow(_status, 5);
        root.Children.Add(_status);
        Root = root;

        UpdateSource();
        UpdateCategories();
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    private static IReadOnlyList<UiColumn<PacketValueEntry>> BuildColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<PacketValueEntry>("名称", new GridLength(1, GridUnitType.Star), entry => Bind(nameof(PacketValueEntry.Name), entry, palette.Text)),
            new UiColumn<PacketValueEntry>("分类", new GridLength(76), entry => Bind(nameof(PacketValueEntry.CategoryText), entry, palette.Muted)),
            new UiColumn<PacketValueEntry>("来源", new GridLength(64), entry => Bind(nameof(PacketValueEntry.SourceLabel), entry, palette.Muted)),
            new UiColumn<PacketValueEntry>("类型", new GridLength(64), entry => Bind(nameof(PacketValueEntry.KindLabel), entry, palette.Muted)),
            new UiColumn<PacketValueEntry>("偏移", new GridLength(52), entry => Bind(nameof(PacketValueEntry.OffsetText), entry, palette.Muted)),
            new UiColumn<PacketValueEntry>("长度", new GridLength(52), entry => Bind(nameof(PacketValueEntry.LengthText), entry, palette.Muted)),
            new UiColumn<PacketValueEntry>("结果", new GridLength(2, GridUnitType.Star), ResultText),
        ];

        static TextBlock Bind(string property, PacketValueEntry entry, IBrush brush)
        {
            var block = Ui.Text(string.Empty, 10.5, brush, mono: true, ellipsis: true);
            block.Bind(TextBlock.TextProperty, new Binding(property) { Source = entry });
            return block;
        }

        static TextBlock ResultText(PacketValueEntry entry)
        {
            var block = Ui.Text(string.Empty, 10.5, entry.ResultBrush, mono: true, ellipsis: true);
            block.Bind(TextBlock.TextProperty, new Binding(nameof(PacketValueEntry.Result)) { Source = entry });
            block.Bind(TextBlock.ForegroundProperty, new Binding(nameof(PacketValueEntry.ResultBrush)) { Source = entry });
            return block;
        }
    }

    private void UpdateSource()
    {
        var palette = Ui.P;
        _sourceRow.Children.Clear();
        foreach (var source in Enum.GetValues<ValueSource>())
        {
            var selected = source == _source;
            _sourceRow.Children.Add(Ui.Clickable(
                Ui.Text(SourceLabel(source), 10.5, selected ? palette.AccentFg : palette.Text, selected ? FontWeight.SemiBold : null),
                () =>
                {
                    _source = source;
                    UpdateSource();
                },
                bg: selected ? palette.Accent : palette.Surface,
                hover: selected ? palette.Accent : palette.Hover,
                border: palette.Border,
                radius: 999,
                padding: new Thickness(10, 3, 10, 3)));
        }

        UpdateKinds();

        // 封包来源才用偏移 / 长度；简单值与表达式用内容框
        _offset.IsEnabled = _source == ValueSource.Packet;
        _length.IsEnabled = _source == ValueSource.Packet;
        _kindRow.IsEnabled = _source != ValueSource.Expression;
        _content.PlaceholderText = _source switch
        {
            ValueSource.Packet => "（封包来源不需要内容）",
            ValueSource.Literal => "内容，如 1234 / 1.5 / DE AD BE EF / 文本",
            _ => "表达式，如 upper({名称}) / sub({名称},0,4)",
        };
        _content.Text = _source == ValueSource.Packet ? string.Empty : _content.Text;
        _submit.Child = Ui.Text(
            _source == ValueSource.Packet ? "从当前包取值" : "求值",
            10.5,
            palette.AccentFg,
            FontWeight.SemiBold);
    }

    private void UpdateKinds()
    {
        var palette = Ui.P;
        _kindRow.Children.Clear();
        foreach (var kind in Enum.GetValues<PacketValueKind>())
        {
            var selected = kind == _kind;
            _kindRow.Children.Add(Ui.Clickable(
                Ui.Text(PacketValueReader.KindLabel(kind), 10.5, selected ? palette.AccentFg : palette.Text, selected ? FontWeight.SemiBold : null),
                () =>
                {
                    _kind = kind;
                    UpdateKinds();
                },
                bg: selected ? palette.Accent : palette.Surface,
                hover: selected ? palette.Accent : palette.Hover,
                border: palette.Border,
                radius: 999,
                padding: new Thickness(10, 3, 10, 3)));
        }
    }

    private static string SourceLabel(ValueSource source) => source switch
    {
        ValueSource.Packet => "从封包",
        ValueSource.Literal => "简单值",
        _ => "表达式",
    };

    /// <summary>重建分类芯片：未分类 + 自定义分类，选中项即新值的归属。</summary>
    private void UpdateCategories()
    {
        var palette = Ui.P;
        _categoryRow.Children.Clear();
        _categoryRow.Children.Add(Chip(string.Empty, "未分类"));
        foreach (var category in _categories)
        {
            _categoryRow.Children.Add(Chip(category, category));
        }

        Border Chip(string value, string label)
        {
            var selected = string.Equals(_category, value, StringComparison.Ordinal);
            return Ui.Clickable(
                Ui.Text(label, 10.5, selected ? palette.AccentFg : palette.Text, selected ? FontWeight.SemiBold : null),
                () =>
                {
                    _category = value;
                    UpdateCategories();
                },
                bg: selected ? palette.Accent : palette.Surface,
                hover: selected ? palette.Accent : palette.Hover,
                border: palette.Border,
                radius: 999,
                padding: new Thickness(10, 3, 10, 3));
        }
    }

    private void AddCategory()
    {
        var name = _categoryInput.Text?.Trim();
        if (string.IsNullOrEmpty(name))
        {
            Status("失败：分类名不能为空。", failed: true);
            return;
        }

        if (_categories.Contains(name, StringComparer.Ordinal))
        {
            Status($"失败：分类「{name}」已存在。", failed: true);
            return;
        }

        _categories.Add(name);
        _category = name;
        _categoryInput.Text = string.Empty;
        UpdateCategories();
        Status($"已新增分类「{name}」：之后添加的值归入该分类");
    }

    private void RemoveCategory()
    {
        if (string.IsNullOrEmpty(_category))
        {
            Status("失败：未分类不能删除。", failed: true);
            return;
        }

        var name = _category;
        _categories.Remove(name);
        foreach (var entry in _entries.Where(entry => string.Equals(entry.Category, name, StringComparison.Ordinal)))
        {
            entry.SetCategory(string.Empty);
        }

        _category = string.Empty;
        UpdateCategories();
        Status($"已删除分类「{name}」：其下的值移入未分类");
    }

    private async Task ImportAsync()
    {
        var picked = await _ui.Files.PickOpenAsync(new UiFilePickerOptions("导入取值器方案（.json）", ["*.json"])).ConfigureAwait(true);
        if (picked.Count == 0)
        {
            return;
        }

        var path = picked[0];

        string text;
        try
        {
            text = await File.ReadAllTextAsync(path).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Status($"失败：读取方案失败：{ex.Message}", failed: true);
            return;
        }

        ValueSetDocument document;
        try
        {
            document = ValueSetDocument.FromJson(text);
        }
        catch (FormatException ex)
        {
            Status($"失败：{ex.Message}", failed: true);
            return;
        }

        _entries.Clear();
        _categories.Clear();
        _categories.AddRange(document.Categories);
        foreach (var item in document.Items)
        {
            document.ItemCategories.TryGetValue(item.Name, out var category);
            _entries.Add(new PacketValueEntry(item, category ?? string.Empty));
        }

        _category = string.Empty;
        UpdateCategories();
        Status($"已导入 {_entries.Count.ToString(CultureInfo.InvariantCulture)} 个值 · {Path.GetFileName(path)}");
    }

    private async Task ExportAsync()
    {
        if (_entries.Count == 0)
        {
            Status("失败：值清单为空，没有可导出的方案。", failed: true);
            return;
        }

        var path = await _ui.Files.PickSaveAsync(new UiFilePickerOptions("导出取值器方案（.json）", ["*.json"])).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        var document = new ValueSetDocument(
            ValueSetDocument.CurrentSchemaVersion,
            _categories.ToList(),
            _entries
                .Where(entry => !string.IsNullOrEmpty(entry.Category))
                .ToDictionary(entry => entry.Name, entry => entry.Category, StringComparer.Ordinal),
            _entries.Select(entry => entry.Item).ToList());
        try
        {
            await File.WriteAllTextAsync(path, document.ToJson()).ConfigureAwait(true);
            Status($"已导出 {_entries.Count.ToString(CultureInfo.InvariantCulture)} 个值 · {Path.GetFileName(path)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Status($"失败：写入方案失败：{ex.Message}", failed: true);
        }
    }

    private async Task SubmitAsync()
    {
        if (BuildItem() is not { } item)
        {
            return;
        }

        var entry = _entries.FirstOrDefault(candidate => string.Equals(candidate.Name, item.Name, StringComparison.Ordinal));
        if (entry is null)
        {
            entry = new PacketValueEntry(item, _category);
            _entries.Add(entry);
        }
        else
        {
            entry.Replace(item);
        }

        await EvaluateAsync(entry).ConfigureAwait(true);
    }

    /// <summary>把表单参数变成值定义；参数非法时给出中文原因并返回 <c>null</c>。</summary>
    private ValueItem? BuildItem()
    {
        var name = _name.Text?.Trim();
        var content = _content.Text?.Trim();
        switch (_source)
        {
            case ValueSource.Packet:
                if (!TryReadInt(_offset.Text, out var offset) || !TryReadInt(_length.Text, out var length))
                {
                    Status("失败：偏移与长度必须是整数。", failed: true);
                    return null;
                }

                if (length <= 0)
                {
                    Status("失败：长度必须 ≥ 1 字节。", failed: true);
                    return null;
                }

                return new PacketValueItem(
                    string.IsNullOrEmpty(name) ? $"{PacketValueReader.KindLabel(_kind)}@{offset}+{length}" : name,
                    offset,
                    length,
                    _kind);

            case ValueSource.Literal:
                if (string.IsNullOrEmpty(content))
                {
                    Status("失败：简单值需要填写内容。", failed: true);
                    return null;
                }

                return new LiteralValueItem(string.IsNullOrEmpty(name) ? NextName("简单值") : name, _kind, content);

            default:
                if (string.IsNullOrEmpty(content))
                {
                    Status("失败：表达式不能为空。", failed: true);
                    return null;
                }

                return new ExpressionValueItem(string.IsNullOrEmpty(name) ? NextName("表达式") : name, content);
        }
    }

    private string NextName(string prefix)
    {
        for (var index = _entries.Count + 1; ; index++)
        {
            var candidate = $"{prefix} {index.ToString(CultureInfo.InvariantCulture)}";
            if (_entries.All(entry => !string.Equals(entry.Name, candidate, StringComparison.Ordinal)))
            {
                return candidate;
            }
        }
    }

    private static bool TryReadInt(string? text, out int value) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    /// <summary>求一行（表达式会连带求它引用的值；循环引用只标错本行）。</summary>
    private async Task EvaluateAsync(PacketValueEntry entry)
    {
        var items = _entries.Select(entry => entry.Item).ToList();
        byte[] packet = [];
        if (items.Any(item => item is PacketValueItem))
        {
            if (await LoadPacketAsync().ConfigureAwait(true) is not { } bytes)
            {
                entry.Fail(_status.Text ?? "没有可用封包。");
                return;
            }

            packet = bytes;
        }

        try
        {
            entry.Apply(new ValueSetEvaluator(items, packet).Evaluate(entry.Name));
            Status($"已求值：{entry.Name} · {entry.SourceLabel} · {entry.KindLabel}");
        }
        catch (FormatException ex)
        {
            entry.Fail(ex.Message);
            Status($"失败：{ex.Message}", failed: true);
        }
    }

    private async Task RecalculateAsync()
    {
        if (_entries.Count == 0)
        {
            Status("值清单为空：先添加一个值再重算。", failed: true);
            return;
        }

        var items = _entries.Select(entry => entry.Item).ToList();
        byte[] packet = [];
        if (items.Any(item => item is PacketValueItem))
        {
            if (await LoadPacketAsync().ConfigureAwait(true) is not { } bytes)
            {
                return;
            }

            packet = bytes;
        }

        var evaluator = new ValueSetEvaluator(items, packet);
        foreach (var entry in _entries)
        {
            try
            {
                entry.Apply(evaluator.Evaluate(entry.Name));
            }
            catch (FormatException ex)
            {
                entry.Fail(ex.Message);
            }
        }

        var failed = _entries.Count(entry => entry.Failed);
        Status(
            failed == 0
                ? $"已重算 {_entries.Count.ToString(CultureInfo.InvariantCulture)} 个值"
                : $"已重算 {_entries.Count.ToString(CultureInfo.InvariantCulture)} 个值，{failed.ToString(CultureInfo.InvariantCulture)} 个失败",
            failed: failed > 0);
    }

    private async Task<byte[]?> LoadPacketAsync()
    {
        if (await _loadHex().ConfigureAwait(true) is not { Length: > 0 } hex)
        {
            Status("失败：没有可用封包：请先在「详情」或「封包」面板选中一个封包。", failed: true);
            return null;
        }

        try
        {
            return PacketValueReader.ParsePacket(hex);
        }
        catch (FormatException ex)
        {
            Status($"失败：封包字节解析异常：{ex.Message}", failed: true);
            return null;
        }
    }

    private Task CopyAsync(PacketValueEntry entry)
    {
        if (string.IsNullOrEmpty(entry.CopyText))
        {
            Status($"「{entry.Name}」没有可复制的结果（先求值成功）。", failed: true);
            return Task.CompletedTask;
        }

        Status($"已复制「{entry.Name}」的取值结果");
        return _host.CopyAsync(entry.CopyText);
    }

    private void Clear()
    {
        _entries.Clear();
        _categories.Clear();
        _category = string.Empty;
        _categoryInput.Text = string.Empty;
        UpdateCategories();
        Status("已清空值清单");
    }

    private void Status(string text, bool failed = false)
    {
        _status.Text = text;
        _status.Foreground = failed ? Ui.P.BadFg : Ui.P.Muted;
    }
}

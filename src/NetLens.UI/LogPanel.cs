namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Kernel.Errors;
using NetLens.UI.Services;

/// <summary>
/// 日志面板（UI 规范 §26.4.14）：读内存环形缓冲（最近 500 条），支持等级 / 来源 / 关键字筛选、
/// 暂停刷新、清空视图、复制与导出 <c>.log</c>；筛选只影响视图，不改日志落点。
/// </summary>
internal sealed class LogPanel
{
    private static readonly (string Label, LogLevel Level)[] Levels =
    [
        ("全部", LogLevel.Trace), ("Debug", LogLevel.Debug), ("Info", LogLevel.Info),
        ("Warn", LogLevel.Warn), ("Error", LogLevel.Error),
    ];

    private static readonly (string Label, string Source)[] Sources =
    [
        ("全部", string.Empty), ("工作区", "WKS"), ("抓包", "CAP"), ("解析", "DIS"),
        ("存储", "STO"), ("应用", "APP"), ("流", "FLW"),
    ];

    private readonly PanelWorkbenchViewModel _vm;
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    // F299：日志实时流入按 30 Hz 合并刷新，避免每条日志都触发一次列表通知。
    private readonly BatchObservableCollection<LogRow> _rows = [];
    private readonly List<(LogLevel Level, Border Root, TextBlock Label)> _levelChips = [];
    private readonly List<(string Source, Border Root, TextBlock Label)> _sourceChips = [];
    private readonly TextBlock _summary;
    private readonly TextBlock _pauseLabel;
    private readonly Border _errorBanner;
    private readonly TextBlock _errorText;
    private readonly Control _table;
    private LogLevel _minLevel = LogLevel.Trace;
    private string _source = string.Empty;
    private string _search = string.Empty;
    private bool _paused;
    private bool _cleared;

    /// <summary>构造日志面板。</summary>
    /// <param name="vm">面板工作台视图模型（日志快照）。</param>
    /// <param name="host">宿主窗口（复制 / 保存 / 异常兜底）。</param>
    /// <param name="ui">界面服务（文件选择 / 通知）。</param>
    public LogPanel(PanelWorkbenchViewModel vm, MainWindow host, UiServices ui)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        _vm = vm;
        _host = host;
        _ui = ui;
        var palette = Ui.P;

        _summary = Ui.Text(string.Empty, 10, palette.Muted, mono: true);
        // 换行容器里不限宽，长摘要会撑破面板；给上限后由 ellipsis 截断
        _summary.MaxWidth = 220;
        _pauseLabel = Ui.Text("暂停刷新", 10.5, palette.Muted);

        var header = Ui.WrapStack(6);
        header.Children.Add(Ui.Icon("clock", 13, palette.Text));
        header.Children.Add(Ui.Text("运行日志", 12, palette.Text, FontWeight.SemiBold));
        header.Children.Add(_summary);
        header.Children.Add(Button("刷新", Refresh));
        var pause = Button("暂停刷新", TogglePause);
        pause.Child = _pauseLabel;
        header.Children.Add(pause);
        header.Children.Add(Button("清空视图", ClearView));
        header.Children.Add(Button("复制", () => _ = _host.RunSafeAsync(CopyAsync)));
        header.Children.Add(Button("导出 .log", () => _ = _host.RunSafeAsync(ExportAsync)));

        var levelRow = Ui.WrapStack(4);
        levelRow.Children.Add(Ui.Text("等级", 10, palette.Muted));
        foreach (var (label, level) in Levels)
        {
            var text = Ui.Text(label, 10, palette.Muted);
            var chip = Chip(text, () =>
            {
                _minLevel = level;
                _cleared = false;
                StyleChips();
                Refresh();
            });
            _levelChips.Add((level, chip, text));
            levelRow.Children.Add(chip);
        }

        var sourceRow = Ui.WrapStack(4);
        sourceRow.Children.Add(Ui.Text("来源", 10, palette.Muted));
        foreach (var (label, source) in Sources)
        {
            var text = Ui.Text(label, 10, palette.Muted);
            var chip = Chip(text, () =>
            {
                _source = source;
                _cleared = false;
                StyleChips();
                Refresh();
            });
            _sourceChips.Add((source, chip, text));
            sourceRow.Children.Add(chip);
        }

        var search = Ui.Input(watermark: "搜索消息 / 事件码 / 分类…", mono: true, height: 24);
        search.TextChanged += (_, _) =>
        {
            _search = search.Text ?? string.Empty;
            _cleared = false;
            Refresh();
        };

        _errorText = Ui.Text(string.Empty, 10.5, palette.BadFg);
        _errorBanner = new Border
        {
            IsVisible = false,
            Background = palette.BadBg,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 6, 8, 6),
            Child = Ui.HStack(8),
        };
        ((StackPanel)_errorBanner.Child!).Children.Add(_errorText);
        ((StackPanel)_errorBanner.Child!).Children.Add(Button("重试", Refresh));

        _table = Ui.TableList(
            BuildColumns(),
            _rows,
            onSelect: null,
            emptyText: "暂无日志",
            emptyHint: "日志面板只读内存环形缓冲（最近 500 条）；操作后点「刷新」或切换回来查看。",
            rowHeight: 24,
            hint: null);

        var body = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto,*"),
            RowSpacing = 6,
            Margin = new Thickness(12, 10, 12, 10),
        };
        body.Children.Add(header);
        Grid.SetRow(levelRow, 1);
        body.Children.Add(levelRow);
        Grid.SetRow(sourceRow, 2);
        body.Children.Add(sourceRow);
        Grid.SetRow(search, 3);
        body.Children.Add(search);
        Grid.SetRow(_errorBanner, 4);
        body.Children.Add(_errorBanner);
        Grid.SetRow(_table, 5);
        body.Children.Add(_table);
        Root = body;
        StyleChips();
        Refresh();
    }

    /// <summary>面板根控件。</summary>
    public Control Root { get; }

    /// <summary>切到本面板时调用：未暂停且未清空视图时刷新快照。</summary>
    public void Activate()
    {
        if (!_paused && !_cleared)
        {
            Refresh();
        }
        else
        {
            UpdateSummary();
        }
    }

    /// <summary>重新读取日志快照并刷新表格（失败显示错误条与重试）。</summary>
    public void Refresh()
    {
        try
        {
            _errorBanner.IsVisible = false;
            if (_cleared)
            {
                _rows.Clear();
                _rows.Flush();
                UpdateSummary();
                return;
            }

            var entries = _vm.SnapshotLogs(_minLevel, _source, _search);
            _rows.Clear();
            var id = 0L;
            foreach (var entry in entries)
            {
                _rows.Add(new LogRow(id++, entry));
            }

            // F299：整批写入后显式冲刷（批量集合不自动冲刷尾批）。
            _rows.Flush();
            UpdateSummary();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _errorBanner.IsVisible = true;
            _errorText.Text = $"读取日志失败：{ex.Message}";
            _summary.Text = "读取失败";
        }
    }

    private void TogglePause()
    {
        _paused = !_paused;
        _pauseLabel.Text = _paused ? "继续刷新" : "暂停刷新";
        UpdateSummary();
        if (!_paused && !_cleared)
        {
            Refresh();
        }
    }

    private void ClearView()
    {
        _cleared = true;
        _rows.Clear();
        _rows.Flush();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        var suffix = _paused ? " · 已暂停" : _cleared ? " · 视图已清空（点刷新重读）" : string.Empty;
        _summary.Text = $"共 {_vm.LogCount.ToString(CultureInfo.InvariantCulture)} 条 · 显示 {_rows.Count.ToString(CultureInfo.InvariantCulture)} 条{suffix}";
    }

    private void StyleChips()
    {
        var palette = Ui.P;
        foreach (var (level, root, label) in _levelChips)
        {
            StyleChip(root, label, level == _minLevel, palette);
        }

        foreach (var (source, root, label) in _sourceChips)
        {
            StyleChip(root, label, string.Equals(source, _source, StringComparison.Ordinal), palette);
        }
    }

    private static void StyleChip(Border root, TextBlock label, bool on, UiPalette palette)
    {
        root.Background = on ? palette.AccentSoft : palette.Transparent;
        root.BorderBrush = on ? palette.Transparent : palette.Border;
        label.Foreground = on ? palette.AccentText : palette.Muted;
        label.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
    }

    private static IReadOnlyList<UiColumn<LogRow>> BuildColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<LogRow>("时间", new GridLength(86), row => Ui.Text(
                row.Entry.At.ToLocalTime().ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture), 10, palette.Muted, mono: true, ellipsis: true)),
            new UiColumn<LogRow>("级别", new GridLength(54), row => Ui.Text(
                row.Entry.Level.ToString(), 10, LevelBrush(row.Entry.Level, palette), FontWeight.SemiBold, mono: true, ellipsis: true)),
            new UiColumn<LogRow>("事件码", new GridLength(74), row => Ui.Text(row.Entry.EventId, 10, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<LogRow>("来源", new GridLength(160), row => Ui.Text(row.Entry.Category, 10, palette.Muted, mono: true, ellipsis: true)),
            new UiColumn<LogRow>("消息", new GridLength(1, GridUnitType.Star), row => Ui.Text(
                row.Entry.Exception is { } ex ? $"{row.Entry.Message}（{ex.GetType().Name}）" : row.Entry.Message,
                10,
                palette.Text,
                ellipsis: true)),
        ];
    }

    private static IBrush LevelBrush(LogLevel level, UiPalette palette) => level switch
    {
        LogLevel.Warn => palette.InfFg,
        LogLevel.Error or LogLevel.Critical => palette.BadFg,
        LogLevel.Debug or LogLevel.Trace => palette.Muted,
        _ => palette.Text,
    };

    private static Border Chip(TextBlock text, Action onClick) => new()
    {
        Height = 22,
        Padding = new Thickness(8, 0, 8, 0),
        CornerRadius = new CornerRadius(999),
        BorderThickness = new Thickness(1),
        BorderBrush = Ui.P.Border,
        Background = Ui.P.Transparent,
        VerticalAlignment = VerticalAlignment.Center,
        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
        Child = text,
    };

    private static Border Button(string text, Action onClick) =>
        Ui.Clickable(Ui.Text(text, 10.5, Ui.P.Muted), onClick, border: Ui.P.Border, radius: 999, padding: new Thickness(8, 3, 8, 3));

    private string BuildText()
    {
        var builder = new StringBuilder();
        foreach (var row in _rows)
        {
            var entry = row.Entry;
            builder.Append(entry.At.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                .Append(" [").Append(entry.Level).Append("] ")
                .Append(entry.EventId).Append(' ')
                .Append(entry.Category).Append(" — ")
                .Append(entry.Message);
            if (entry.Exception is { } ex)
            {
                builder.Append(" | ").Append(ex.GetType().Name).Append(": ").Append(ex.Message);
            }

            builder.Append('\n');
        }

        return builder.ToString();
    }

    private Task CopyAsync() => _host.CopyAsync(BuildText());

    private async Task ExportAsync()
    {
        var path = await _ui.Files.PickSaveAsync(new UiFilePickerOptions("导出日志（.log）", ["*.log"])).ConfigureAwait(true);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        try
        {
            await File.WriteAllTextAsync(path, BuildText()).ConfigureAwait(true);
            _summary.Text = $"已导出 {_rows.Count.ToString(CultureInfo.InvariantCulture)} 条 · {Path.GetFileName(path)}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _ui.Notifications.Show(UiNotificationLevel.Warning, LogEvents.UiInteractionDegraded, $"导出日志失败：{ex.Message}");
        }
    }

    private sealed record LogRow(long Id, LogEntry Entry);
}

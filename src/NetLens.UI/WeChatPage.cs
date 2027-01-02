namespace NetLens.UI;

using System.ComponentModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using NetLens.Application.Dto;
using NetLens.Kernel.WeChat;
using NetLens.UI.Services;

/// <summary>
/// 微信与小程序工作台页（UI 规范 §32）：合规授权门控 → 包列表（导入 / 解包 / 删除）→ 产物文件与只读内容预览。
/// 视图零业务逻辑：所有读写经 <see cref="WeChatViewModel"/>（应用层用例），未授权时不渲染任何包/文件数据（§32.1）。
/// </summary>
internal sealed class WeChatPage
{
    private readonly WeChatViewModel _vm;
    private readonly MainWindow _host;
    private readonly UiServices _ui;
    private readonly TextBlock _consentTag;
    private readonly TextBlock _packageSummary = Ui.Text(string.Empty, 10.5, Ui.P.Muted);
    private readonly List<(Border Chip, TextBlock Label, Control Content)> _tabChips = [];

    /// <summary>构建微信与小程序工作台页。</summary>
    /// <param name="vm">微信工作台视图模型。</param>
    /// <param name="host">宿主窗口（异步安全执行与弹窗）。</param>
    /// <param name="ui">界面服务聚合（文件选择 / 对话框）。</param>
    public WeChatPage(WeChatViewModel vm, MainWindow host, UiServices ui)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(ui);
        _vm = vm;
        _host = host;
        _ui = ui;
        var palette = Ui.P;

        var stack = Ui.VStack(12);
        stack.Margin = new Thickness(16);

        // 顶部：标题 + 模块/合规/格式徽标
        var title = Ui.HStack(8);
        title.Children.Add(Ui.Icon("cube", 16, palette.Text));
        title.Children.Add(Ui.Text("微信与小程序", 16, palette.Text, FontWeight.SemiBold));
        title.Children.Add(Ui.Tag("M23 · 已启用", palette.TagGreenBg, palette.TagGreenFg, 10, 18, 3));
        _consentTag = new TextBlock { FontSize = 10, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(_consentTag);
        title.Children.Add(Ui.Tag("wxapkg", palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        title.Children.Add(Ui.Tag("V1MMWX", palette.AccentSoft, palette.AccentText, 10, 18, 3));
        title.Children.Add(Ui.Tag("只读解包 · 不重打包", palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3));
        stack.Children.Add(title);

        // 环境条：授权态 / 包 / 候选 / 高危 / 关联流量一行总览
        var envBar = new Border
        {
            Background = palette.Surface,
            BorderBrush = palette.Border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(4),
            Padding = new Thickness(10, 6, 10, 6),
        };
        var envText = Ui.Text(string.Empty, 10.5, palette.Muted, mono: true, ellipsis: true);
        envText.Bind(TextBlock.TextProperty, new Binding(nameof(WeChatViewModel.EnvironmentText)) { Source = _vm });
        envBar.Child = envText;
        stack.Children.Add(envBar);

        stack.Children.Add(BuildConsentCard());
        stack.Children.Add(BuildTabbed());

        var status = Ui.Text(string.Empty, 10.5, palette.Muted, ellipsis: true);
        status.Bind(TextBlock.TextProperty, new Binding(nameof(WeChatViewModel.StatusText)) { Source = _vm });
        stack.Children.Add(status);

        Root = new Border
        {
            Background = palette.Bg,
            Child = new ScrollViewer
            {
                Content = stack,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            },
        };

        _vm.PropertyChanged += OnVmChanged;
        UpdateChrome();
    }

    /// <summary>页面根控件。</summary>
    public Control Root { get; }

    /// <summary>页面显示时调用：首次自动检查授权状态（已加载则跳过）。</summary>
    public Task ActivateAsync() => _host.RunSafeAsync(() => _vm.ActivateAsync());

    private Border BuildConsentCard()
    {
        var palette = Ui.P;
        var body = Ui.VStack(10);
        body.MaxWidth = 680;
        body.HorizontalAlignment = HorizontalAlignment.Center;
        body.Margin = new Thickness(24, 28, 24, 28);

        var heading = Ui.Text("使用前确认", 14, palette.Text, FontWeight.SemiBold);
        heading.HorizontalAlignment = HorizontalAlignment.Center;
        body.Children.Add(heading);

        var lines = new TextBlock
        {
            Text = "· 仅处理本人设备/账号或已获得明确授权的目标；\n"
                + "· 所有解析、解密与解包均在本机完成，不上传任何数据；\n"
                + "· 不破解 MMTLS、不绕过证书固定，只读解包、不重打包、不执行包内代码；\n"
                + "· 产物只写入会话库同目录的 data/wechat，不写回微信目录。",
            FontSize = 11.5,
            Foreground = palette.Muted,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 21,
            MaxWidth = 600,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        body.Children.Add(lines);

        var actions = Ui.HStack(8);
        actions.HorizontalAlignment = HorizontalAlignment.Center;
        actions.Children.Add(Ui.Clickable(
            Ui.Text("同意并继续", 11, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(() => _vm.AcceptConsentAsync()),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(14, 5, 14, 5)));
        actions.Children.Add(Ui.Clickable(
            Ui.Text("刷新授权状态", 11, palette.Muted),
            () => _ = _host.RunSafeAsync(() => _vm.RefreshAsync()),
            radius: 4,
            padding: new Thickness(12, 5, 12, 5)));
        body.Children.Add(actions);

        var card = Ui.Card(body);
        card.Bind(Visual.IsVisibleProperty, new Binding(nameof(WeChatViewModel.NeedsConsent)) { Source = _vm });
        return card;
    }

    /// <summary>§32 页签容器：包与产物 / 本机发现 / 静态风险 / 关联流量，切换只改显隐、不重载数据。</summary>
    private StackPanel BuildTabbed()
    {
        var pages = new (string Title, Control Content)[]
        {
            ("包与产物", BuildWorkspace()),
            ("本机发现", BuildSourcesCard()),
            ("静态风险", BuildRisksCard()),
            ("关联流量", BuildTrafficCard()),
        };

        var stack = Ui.VStack(10);
        var bar = Ui.HStack(6);
        for (var index = 0; index < pages.Length; index++)
        {
            var target = index;
            var label = Ui.Text(pages[index].Title, 10.5, Ui.P.Muted);
            var chip = Ui.Clickable(label, () => SelectTab(target), radius: 4, padding: new Thickness(12, 4, 12, 4));
            bar.Children.Add(chip);
            _tabChips.Add((chip, label, pages[index].Content));
        }

        stack.Children.Add(bar);
        foreach (var (_, _, content) in _tabChips)
        {
            stack.Children.Add(content);
        }

        SelectTab(0);
        return stack;
    }

    /// <summary>切换页签：只显隐对应内容，并把当前页签文字高亮。</summary>
    private void SelectTab(int index)
    {
        if (index < 0 || index >= _tabChips.Count)
        {
            return;
        }

        for (var current = 0; current < _tabChips.Count; current++)
        {
            var active = current == index;
            var (_, label, content) = _tabChips[current];
            content.IsVisible = active;
            label.Foreground = active ? Ui.P.AccentText : Ui.P.Muted;
            label.FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal;
        }
    }

    private Grid BuildWorkspace()
    {
        var palette = Ui.P;
        var workspace = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), RowSpacing = 10 };
        workspace.Bind(Visual.IsVisibleProperty, new Binding(nameof(WeChatViewModel.IsConsentAccepted)) { Source = _vm });

        // 工具条：导入 / 解包 / 删除 / 刷新 / 撤回授权 + appid 输入
        var toolbar = Ui.HStack(8);
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("导入…", 10.5, palette.AccentFg, FontWeight.SemiBold),
            () => _ = _host.RunSafeAsync(ImportAsync),
            bg: palette.Accent,
            hover: palette.Accent,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("解包", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(UnpackSelectedAsync),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("扫描本机", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.DiscoverSourcesAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("风险扫描", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.ScanRisksAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("关联流量", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.MatchTrafficAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(12, 4, 12, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("清理旧包", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(CleanupAsync),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("删除", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(DeleteSelectedAsync),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("刷新", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(() => _vm.RefreshAsync()),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        toolbar.Children.Add(Ui.Clickable(
            Ui.Text("撤回授权", 10.5, palette.Muted),
            () => _ = _host.RunSafeAsync(RevokeAsync),
            radius: 4,
            padding: new Thickness(10, 4, 10, 4)));
        toolbar.Children.Add(Ui.Text("appid", 10.5, palette.Muted));
        var appIdInput = Ui.Input(watermark: "wx0123456789abcdef（V1MMWX 解包用）", mono: true, height: 24);
        appIdInput.Width = 240;
        appIdInput.Bind(TextBox.TextProperty, new Binding(nameof(WeChatViewModel.AppIdInput)) { Source = _vm, Mode = BindingMode.TwoWay });
        toolbar.Children.Add(appIdInput);
        toolbar.Children.Add(_packageSummary);
        workspace.Children.Add(toolbar);

        // 主体：左包列表，右产物文件 + 只读内容预览
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("1.05*,0.95*"), ColumnSpacing = 10 };

        var packagesCard = Ui.Card(BuildPackagesArea(), padding: new Thickness(8));
        body.Children.Add(packagesCard);

        var right = BuildFilesArea();
        Grid.SetColumn(right, 1);
        body.Children.Add(right);

        Grid.SetRow(body, 1);
        workspace.Children.Add(body);
        return workspace;
    }

    private Control BuildPackagesArea()
    {
        var list = Ui.TableList(
            BuildPackageColumns(),
            _vm.Packages,
            package => _ = _host.RunSafeAsync(() => _vm.SelectPackageAsync(package)),
            "尚未导入小程序包",
            "点击「导入…」选择 wxapkg（明文）或 V1MMWX（加密）包；解包后可查看产物文件。",
            30);
        return list;
    }

    private Grid BuildFilesArea()
    {
        var palette = Ui.P;
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto,*"), RowSpacing = 6 };
        var filesHeader = Ui.HStack(8);
        filesHeader.Children.Add(Ui.Text("产物文件", 11.5, palette.Text, FontWeight.SemiBold));
        filesHeader.Children.Add(Ui.Text("仅已解包的包可用；点击文件查看只读内容", 10, palette.Muted));
        grid.Children.Add(filesHeader);

        var files = Ui.TableList(
            BuildFileColumns(),
            _vm.Files,
            file => _ = _host.RunSafeAsync(() => _vm.OpenFileAsync(file)),
            "尚无产物文件",
            "选择已解包的包后自动加载产物清单。",
            28);
        Grid.SetRow(files, 1);
        grid.Children.Add(files);

        var previewHeader = Ui.HStack(8);
        previewHeader.Children.Add(Ui.Text("文件内容（只读）", 11.5, palette.Text, FontWeight.SemiBold));
        previewHeader.Children.Add(Ui.Text("文本按严格 UTF-8 解码；二进制与超大文件给出说明", 10, palette.Muted));
        previewHeader.Children.Add(Ui.Clickable(
            Ui.Text("美化", 10.5, palette.Text),
            () => _ = _host.RunSafeAsync(() => _vm.BeautifyAsync()),
            bg: palette.Surface,
            border: palette.Border,
            radius: 4,
            padding: new Thickness(10, 3, 10, 3)));
        var notice = Ui.Text(string.Empty, 10, palette.Muted, ellipsis: true);
        notice.Bind(TextBlock.TextProperty, new Binding(nameof(WeChatViewModel.PreviewNotice)) { Source = _vm });
        previewHeader.Children.Add(notice);
        Grid.SetRow(previewHeader, 2);
        grid.Children.Add(previewHeader);

        var preview = Ui.TextArea("选择产物文件查看内容", readOnly: true);
        preview.Bind(TextBox.TextProperty, new Binding(nameof(WeChatViewModel.FilePreviewText)) { Source = _vm, Mode = BindingMode.OneWay });
        Grid.SetRow(preview, 3);
        grid.Children.Add(preview);
        return grid;
    }

    private static IReadOnlyList<UiColumn<MiniProgramPackageDto>> BuildPackageColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<MiniProgramPackageDto>("名称", new GridLength(1, GridUnitType.Star), package => Ui.Text(package.DisplayName, 11, palette.Text, ellipsis: true)),
            new UiColumn<MiniProgramPackageDto>("格式", new GridLength(70), package => Ui.Text(package.Format, 10.5, palette.Muted)),
            new UiColumn<MiniProgramPackageDto>("状态", new GridLength(86), package => PackageStatusTag(package.Status)),
            new UiColumn<MiniProgramPackageDto>("AppID", new GridLength(130), package => Ui.Text(package.AppId ?? "-", 10.5, palette.Muted, mono: true, ellipsis: true)),
            new UiColumn<MiniProgramPackageDto>("字节", new GridLength(64), package => Ui.Text(package.SizeBytes.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<MiniProgramPackageDto>("错误码", new GridLength(74), package => Ui.Text(package.ErrorCode ?? "-", 10.5, package.ErrorCode is null ? palette.Muted : palette.BadFg, mono: true)),
        ];
    }

    private static IReadOnlyList<UiColumn<MiniProgramFileDto>> BuildFileColumns()
    {
        var palette = Ui.P;
        return
        [
            new UiColumn<MiniProgramFileDto>("路径", new GridLength(1, GridUnitType.Star), file => Ui.Text(file.Path, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<MiniProgramFileDto>("类型", new GridLength(74), file => Ui.Text(file.Kind, 10, palette.Muted)),
            new UiColumn<MiniProgramFileDto>("字节", new GridLength(64), file => Ui.Text(file.Size.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
        ];
    }

    private static Border PackageStatusTag(string status)
    {
        var palette = Ui.P;
        return status switch
        {
            MiniProgramPackageStatus.Unpacked => Ui.Tag(status, palette.OkBg, palette.OkFg, 10, 18, 3),
            MiniProgramPackageStatus.Failed => Ui.Tag(status, palette.BadBg, palette.BadFg, 10, 18, 3),
            MiniProgramPackageStatus.Decrypting => Ui.Tag(status, palette.HiBg, palette.HiFg, 10, 18, 3),
            MiniProgramPackageStatus.Unsupported => Ui.Tag(status, palette.TagAmberBg, palette.TagAmberFg, 10, 18, 3),
            _ => Ui.Tag(status, palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3),
        };
    }

    /// <summary>静态风险卡片（F324）：仅「风险扫描」后出现，条目只做提示，不是安全结论。</summary>
    private Border BuildRisksCard()
    {
        var palette = Ui.P;
        var body = Ui.VStack(8);
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Text("静态风险", 11.5, palette.Text, FontWeight.SemiBold));
        header.Children.Add(Ui.Text("只读文本类文件命中规则；仅提示，不等于安全结论", 10, palette.Muted));
        var summary = Ui.Text(string.Empty, 10, palette.Muted);
        summary.Bind(TextBlock.TextProperty, new Binding(nameof(WeChatViewModel.RiskSummary)) { Source = _vm });
        header.Children.Add(summary);
        body.Children.Add(header);

        IReadOnlyList<UiColumn<MiniProgramRiskDto>> columns =
        [
            new UiColumn<MiniProgramRiskDto>("等级", new GridLength(58), risk => RiskLevelTag(risk.Level)),
            new UiColumn<MiniProgramRiskDto>("文件", new GridLength(1.2, GridUnitType.Star), risk => Ui.Text(risk.File, 10.5, palette.Text, mono: true, ellipsis: true)),
            new UiColumn<MiniProgramRiskDto>("规则", new GridLength(150), risk => Ui.Text(risk.RuleId, 10, palette.Muted, mono: true, ellipsis: true)),
            new UiColumn<MiniProgramRiskDto>("说明", new GridLength(1.4, GridUnitType.Star), risk => Ui.Text(risk.Summary, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<MiniProgramRiskDto>("证据", new GridLength(1.2, GridUnitType.Star), risk => Ui.Text(risk.Evidence ?? "-", 10, palette.Muted, mono: true, ellipsis: true)),
        ];
        body.Children.Add(Ui.TableList(columns, _vm.Risks, null, "未发现风险条目", "点击工具条「风险扫描」对当前包做静态检查。", 28));

        return Ui.Card(body);
    }

    /// <summary>本机发现卡片（F318）：只读扫描常见位置，点一行即导入。</summary>
    private Border BuildSourcesCard()
    {
        var palette = Ui.P;
        var body = Ui.VStack(8);
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Text("本机发现", 11.5, palette.Text, FontWeight.SemiBold));
        header.Children.Add(Ui.Text("只读扫描我的文档下微信 Applet 目录；点一行即导入（appid 取路径推断值）", 10, palette.Muted));
        var summary = Ui.Text(string.Empty, 10, palette.Muted);
        summary.Bind(TextBlock.TextProperty, new Binding(nameof(WeChatViewModel.SourceSummary)) { Source = _vm });
        header.Children.Add(summary);
        body.Children.Add(header);

        IReadOnlyList<UiColumn<MiniProgramSourceDto>> columns =
        [
            new UiColumn<MiniProgramSourceDto>("文件", new GridLength(1.4, GridUnitType.Star), source => Ui.Text(source.FileName, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<MiniProgramSourceDto>("AppID", new GridLength(130), source => Ui.Text(source.AppId ?? "-", 10, palette.Muted, mono: true, ellipsis: true)),
            new UiColumn<MiniProgramSourceDto>("版本", new GridLength(56), source => Ui.Text(source.Version?.ToString(CultureInfo.InvariantCulture) ?? "-", 10.5, palette.Muted, mono: true)),
            new UiColumn<MiniProgramSourceDto>("字节", new GridLength(72), source => Ui.Text(source.SizeBytes.ToString(CultureInfo.InvariantCulture), 10.5, palette.Text, mono: true), Right: true),
            new UiColumn<MiniProgramSourceDto>("修改时间", new GridLength(120), source => Ui.Text(source.ModifiedAt.ToLocalTime().ToString("MM-dd HH:mm", CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<MiniProgramSourceDto>("格式", new GridLength(110), source => Ui.Text(source.Format, 10, palette.Muted)),
        ];
        body.Children.Add(Ui.TableList(
            columns,
            _vm.Sources,
            source => _ = _host.RunSafeAsync(() => _vm.ImportSourceAsync(source)),
            "未发现候选包",
            "点击工具条「扫描本机」在常见位置查找 .wxapkg。",
            28));

        return Ui.Card(body);
    }

    private Border BuildTrafficCard()
    {
        var palette = Ui.P;
        var body = Ui.VStack(8);
        var header = Ui.HStack(8);
        header.Children.Add(Ui.Text("关联流量", 11.5, palette.Text, FontWeight.SemiBold));
        header.Children.Add(Ui.Text("来自最近会话 Referer 中的 appid；不对无 Referer 的请求做猜测", 10, palette.Muted));
        var summary = Ui.Text(string.Empty, 10, palette.Muted);
        summary.Bind(TextBlock.TextProperty, new Binding(nameof(WeChatViewModel.TrafficSummary)) { Source = _vm });
        header.Children.Add(summary);
        body.Children.Add(header);

        IReadOnlyList<UiColumn<MiniProgramTrafficHitDto>> columns =
        [
            new UiColumn<MiniProgramTrafficHitDto>("时间", new GridLength(120), hit => Ui.Text(hit.Timestamp.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture), 10, palette.Muted, mono: true)),
            new UiColumn<MiniProgramTrafficHitDto>("方法", new GridLength(52), hit => Ui.Text(hit.Method, 10.5, palette.Text, mono: true)),
            new UiColumn<MiniProgramTrafficHitDto>("URL", new GridLength(1.6, GridUnitType.Star), hit => Ui.Text(hit.Url, 10.5, palette.Text, ellipsis: true)),
            new UiColumn<MiniProgramTrafficHitDto>("状态", new GridLength(48), hit => Ui.Text(hit.StatusCode?.ToString(CultureInfo.InvariantCulture) ?? "-", 10.5, palette.Muted, mono: true), Right: true),
            new UiColumn<MiniProgramTrafficHitDto>("AppID", new GridLength(130), hit => Ui.Text(hit.AppId, 10, palette.Muted, mono: true, ellipsis: true)),
            new UiColumn<MiniProgramTrafficHitDto>("版本", new GridLength(56), hit => Ui.Text(hit.Version?.ToString(CultureInfo.InvariantCulture) ?? "-", 10.5, palette.Muted, mono: true)),
        ];
        body.Children.Add(Ui.TableList(
            columns,
            _vm.Traffic,
            null,
            "尚未关联流量",
            "确认授权后点击工具条「关联流量」，按当前 appid 扫描最近会话。",
            28));

        return Ui.Card(body);
    }

    private static Border RiskLevelTag(string level)
    {
        var palette = Ui.P;
        return level switch
        {
            "High" => Ui.Tag(level, palette.BadBg, palette.BadFg, 10, 18, 3),
            "Medium" => Ui.Tag(level, palette.TagAmberBg, palette.TagAmberFg, 10, 18, 3),
            _ => Ui.Tag(level, palette.TagSlateBg, palette.TagSlateFg, 10, 18, 3),
        };
    }

    private async Task CleanupAsync()
    {
        var confirmed = await _ui.Dialogs.ConfirmAsync(
            "清理旧包",
            "将保留最新的 20 个小程序包，其余包记录与解包产物会被删除（不可恢复）。继续吗？",
            "清理",
            "取消").ConfigureAwait(true);
        if (confirmed)
        {
            await _vm.ApplyRetentionAsync(ct: CancellationToken.None).ConfigureAwait(true);
        }
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(WeChatViewModel.IsConsentAccepted) or nameof(WeChatViewModel.Packages))
        {
            UpdateChrome();
        }
    }

    private void UpdateChrome()
    {
        var palette = Ui.P;
        _consentTag.Text = _vm.IsConsentAccepted ? "合规状态 · 已授权" : "合规状态 · 未授权";
        _consentTag.Foreground = _vm.IsConsentAccepted ? palette.OkFg : palette.TagAmberFg;
        _packageSummary.Text = _vm.IsConsentAccepted
            ? $"共 {_vm.Packages.Count} 个包 · 已解包 {_vm.Packages.Count(package => package.Status == MiniProgramPackageStatus.Unpacked)} 个"
            : string.Empty;
    }

    private async Task ImportAsync()
    {
        var picked = await _ui.Files.PickOpenAsync(new UiFilePickerOptions("导入小程序包（wxapkg / V1MMWX）", ["*.wxapkg", "*.bin", "*.*"])).ConfigureAwait(true);
        if (picked.Count == 0)
        {
            return;
        }

        await _vm.ImportAsync(picked[0], _vm.AppIdInput, CancellationToken.None).ConfigureAwait(true);
    }

    private async Task UnpackSelectedAsync()
    {
        var overwrite = string.Equals(_vm.SelectedPackage?.Status, MiniProgramPackageStatus.Unpacked, StringComparison.Ordinal);
        await _vm.UnpackSelectedAsync(overwrite, CancellationToken.None).ConfigureAwait(true);
    }

    private async Task DeleteSelectedAsync()
    {
        if (_vm.SelectedPackage is not { } package)
        {
            return;
        }

        var confirmed = await _ui.Dialogs.ConfirmAsync(
            "删除小程序包",
            $"将删除「{package.DisplayName}」的包记录与解包产物（不可恢复）。继续吗？",
            "删除",
            "取消").ConfigureAwait(true);
        if (confirmed)
        {
            await _vm.DeleteSelectedAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }

    private async Task RevokeAsync()
    {
        var confirmed = await _ui.Dialogs.ConfirmAsync(
            "撤回授权",
            "撤回后将立即清空并停用小程序包数据，再次使用需重新确认授权。继续吗？",
            "撤回",
            "取消").ConfigureAwait(true);
        if (confirmed)
        {
            await _vm.RevokeConsentAsync(CancellationToken.None).ConfigureAwait(true);
        }
    }
}

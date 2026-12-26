namespace NetLens.UI;

using System.ComponentModel;

/// <summary>左侧导航页面（原型：抓包工作台 / 应用抓包 / Web 抓包 / 归属诊断 / 微信与小程序 + 会话管理 / 协议工具箱 / 配置中心）。</summary>
public enum ShellPage
{
    /// <summary>抓包工作台（网卡通道，四视图）。</summary>
    Nic,

    /// <summary>应用抓包（应用通道，四视图）。</summary>
    App,

    /// <summary>Web 抓包（基于导入会话的事务视图）。</summary>
    Web,

    /// <summary>归属诊断。</summary>
    Diag,

    /// <summary>微信与小程序（模块未启用时显示占位）。</summary>
    WeChat,

    /// <summary>会话管理（导入 / 会话 / 包 / 过滤 / 搜索 / 导出）。</summary>
    Sessions,

    /// <summary>协议工具箱。</summary>
    Toolbox,

    /// <summary>配置中心（抓包环境 / 接口 / 运行中应用）。</summary>
    Config,

    /// <summary>面板工作台（§26.4：7 组面板、能力门控与布局记忆）。</summary>
    Panels,

    /// <summary>插件中心（M15：插件列表 / 权限授权 / 加载与启停）。</summary>
    Plugins,
}

/// <summary>外壳视图模型：左侧导航页面（一页一条通道）+ 统一状态栏文本。</summary>
public sealed class ShellViewModel : ObservableObject
{
    private int _selectedTabIndex;
    private ShellPage _page = ShellPage.Nic;

    /// <summary>构造外壳视图模型。</summary>
    public ShellViewModel(
        CaptureViewModel capture,
        MainViewModel library,
        ToolboxViewModel toolbox,
        FollowStreamViewModel follow,
        PanelWorkbenchViewModel panels,
        DecoderViewModel decoder,
        WeChatViewModel weChat,
        CaptureTargetsBarViewModel targetsBar,
        AppPickerViewModel? picker = null,
        AttributionDiagnosticsViewModel? attributionDiagnostics = null,
        PluginCenterViewModel? pluginCenter = null)
    {
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(toolbox);
        ArgumentNullException.ThrowIfNull(follow);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(weChat);
        ArgumentNullException.ThrowIfNull(targetsBar);
        Capture = capture;
        Library = library;
        Toolbox = toolbox;
        Follow = follow;
        Panels = panels;
        Decoder = decoder;
        WeChat = weChat;
        TargetsBar = targetsBar;
        Picker = picker;
        AttributionDiagnostics = attributionDiagnostics;
        PluginCenter = pluginCenter;
        Capture.PropertyChanged += OnChildChanged;
        Library.PropertyChanged += OnChildChanged;
        Toolbox.PropertyChanged += OnChildChanged;
        WeChat.PropertyChanged += OnChildChanged;
    }

    /// <summary>实时抓包页（网卡 / 应用两个通道共用同一采集状态）。</summary>
    public CaptureViewModel Capture { get; }

    /// <summary>会话与包（资料库）页。</summary>
    public MainViewModel Library { get; }

    /// <summary>协议工具箱页。</summary>
    public ToolboxViewModel Toolbox { get; }

    /// <summary>追踪流窗口视图模型（按会话列出流并重组内容）。</summary>
    public FollowStreamViewModel Follow { get; }

    /// <summary>面板工作台视图模型（§26.3：清单 / 门控 / 布局 / 日志）。</summary>
    public PanelWorkbenchViewModel Panels { get; }

    /// <summary>解码器视图模型（§26.4.12：内置可逆编解码器与测试区）。</summary>
    public DecoderViewModel Decoder { get; }

    /// <summary>微信与小程序工作台视图模型（§32：合规门控、包管理、只读源码查看）。</summary>
    public WeChatViewModel WeChat { get; }

    /// <summary>抓包目标条视图模型（§21.7.2：已选应用 chips / 包含子进程开关 / 归属统计与警告）。</summary>
    public CaptureTargetsBarViewModel TargetsBar { get; }

    /// <summary>应用选择器视图模型（§21.7.1：候选多选 / 包含子进程 / 包含未来新实例 / 排除列表；可空表示宿主未接入）。</summary>
    public AppPickerViewModel? Picker { get; }

    /// <summary>归属诊断视图模型（§5：组件可用性 / 过滤计数 / 未归属率 / 流归属表 / 组件指南与诊断包导出；可空表示宿主未接入）。</summary>
    public AttributionDiagnosticsViewModel? AttributionDiagnostics { get; }

    /// <summary>插件中心视图模型（可空表示宿主未接入）。</summary>
    public PluginCenterViewModel? PluginCenter { get; }

    /// <summary>当前导航页面。</summary>
    public ShellPage Page
    {
        get => _page;
        set
        {
            if (SetProperty(ref _page, value))
            {
                OnPropertyChanged(nameof(IsChannelPage));
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>当前页是否抓包通道页（显示会话条 / 目标条 / 工具栏 / 菜单栏 / 筛选栏）。</summary>
    public bool IsChannelPage => Page is ShellPage.Nic or ShellPage.App or ShellPage.Web;

    /// <summary>当前页签序号（兼容旧接口；0 实时抓包 / 1 会话与包 / 2 工具箱）。</summary>
    public int SelectedTabIndex
    {
        get => _selectedTabIndex;
        set
        {
            if (SetProperty(ref _selectedTabIndex, value))
            {
                OnPropertyChanged(nameof(StatusText));
            }
        }
    }

    /// <summary>状态栏文本（跟随当前页面）。</summary>
    public string StatusText => Page switch
    {
        ShellPage.Nic or ShellPage.App => Capture.StatusText,
        ShellPage.Web or ShellPage.Diag or ShellPage.Sessions => Library.StatusText,
        ShellPage.Toolbox => Toolbox.StatusText,
        ShellPage.Config => "配置中心：抓包环境与运行中应用",
        ShellPage.Panels => Panels.StatusText,
        ShellPage.Plugins => PluginCenter?.StatusText ?? "插件中心未接入",
        ShellPage.WeChat => WeChat.StatusText,
        _ => WeChat.StatusText,
    };

    /// <summary>导航到指定页面。</summary>
    /// <param name="page">目标页面。</param>
    public void Navigate(ShellPage page) => Page = page;

    /// <summary>初始化各页数据；任一页失败只影响自己的状态文本，不影响其它页。</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await Capture.LoadAsync(ct).ConfigureAwait(true);
        await Library.RefreshAsync(ct).ConfigureAwait(true);
        await Toolbox.LoadAsync(ct).ConfigureAwait(true);
        await WeChat.LoadAsync(ct).ConfigureAwait(true);
    }

    private void OnChildChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(CaptureViewModel.StatusText) or nameof(MainViewModel.StatusText) or nameof(ToolboxViewModel.StatusText) or nameof(WeChatViewModel.StatusText))
        {
            OnPropertyChanged(nameof(StatusText));
        }
    }
}

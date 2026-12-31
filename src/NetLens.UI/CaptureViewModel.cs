namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Events;
using NetLens.Kernel.Models;
using NetLens.UI.Services;

/// <summary>
/// 实时抓包视图模型：网卡/应用两种来源 → 开始/停止 → 增量拉取包表 → 选中包看协议树。
/// 抓包本身在后台任务里跑（用例阻塞到结束或被取消）；界面只按 <see cref="PollAsync"/> 的节拍做游标分页查询。
/// </summary>
public sealed class CaptureViewModel : ObservableObject
{
    private const int LivePageSize = 200;

    /// <summary>应用 / 清除显示过滤器时每次向查询层取的页大小（逐页拉全，避免把超过一页的结果截断）。</summary>
    private const int FilterPageSize = 2000;

    private readonly ListNetworkInterfacesUseCase _interfaces;
    private readonly ListRunningAppsUseCase _apps;
    private readonly ListSessionsUseCase _listSessions;
    private readonly StartCaptureUseCase _capture;
    private readonly QueryPacketsUseCase _query;
    private readonly GetPacketDetailUseCase _detail;
    private readonly GetPacketHexUseCase _packetHex;
    private readonly ManagePacketNotesUseCase? _notes;
    private readonly IAppEventBus? _events;
    private readonly PacketPresentationService _presentation;
    private readonly EnsureCertificateUseCase? _certificate;
    private readonly GetAppCaptureSummaryUseCase? _appSummary;
    private readonly UpdateCaptureTargetsUseCase? _updateTargets;
    private readonly UpdateCaptureInterfacesUseCase? _updateInterfaces;

    private Action? _cancel;
    // F199：已选网卡按顺序保存（第一张为主选）；多于一张时走多源归并采集。
    private readonly List<NetworkInterfaceDto> _selectedInterfaces = [];
    private RunningAppDto? _selectedApp;
    private AppCaptureSelection? _pendingSelection;
    private string _selectedMode = "网卡";
    private string _bpfFilter = string.Empty;
    private string _displayFilter = string.Empty;
    private string _appliedFilter = string.Empty;
    private string _maxPacketsText = string.Empty;
    private bool _proxyEnabled;
    private string _proxyPortText = "8888";
    private bool _systemProxyEnabled;
    private string _statusText = "选择接口后点击「开始抓包」";
    /// <summary>最近一次实时抓包所属通道（<c>网卡通道</c> / <c>应用通道</c>）：启动时按模式定格，切页不改写。</summary>
    private string _lastCaptureChannel = "网卡通道";
    private string _detailText = "选择包表中的一行查看协议树。";
    private PacketRowDto? _selectedPacket;
    private long? _sessionId;
    private long _lastSequence;
    private long _seen;
    /// <summary>启动抓包前已有会话的最大 ID：轮询只认比它新的会话，避免启动瞬间把上一会话误当成本次抓包。</summary>
    private long _sessionBaseline;
    private bool _isCapturing;
    private bool _interfacesAvailable;

    /// <summary>构造抓包视图模型。</summary>
    public CaptureViewModel(
        ListNetworkInterfacesUseCase interfaces,
        ListRunningAppsUseCase apps,
        ListSessionsUseCase listSessions,
        StartCaptureUseCase capture,
        QueryPacketsUseCase query,
        GetPacketDetailUseCase detail,
        GetPacketHexUseCase packetHex,
        ManagePacketNotesUseCase? notes = null,
        IAppEventBus? events = null,
        PacketPresentationService? presentation = null,
        EnsureCertificateUseCase? certificate = null,
        GetAppCaptureSummaryUseCase? appSummary = null,
        UpdateCaptureTargetsUseCase? updateTargets = null,
        UpdateCaptureInterfacesUseCase? updateInterfaces = null)
    {
        ArgumentNullException.ThrowIfNull(interfaces);
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(listSessions);
        ArgumentNullException.ThrowIfNull(capture);
        ArgumentNullException.ThrowIfNull(query);
        ArgumentNullException.ThrowIfNull(detail);
        ArgumentNullException.ThrowIfNull(packetHex);
        _interfaces = interfaces;
        _apps = apps;
        _listSessions = listSessions;
        _capture = capture;
        _query = query;
        _detail = detail;
        _packetHex = packetHex;
        _notes = notes;
        _events = events;
        _presentation = presentation ?? new PacketPresentationService();
        _certificate = certificate;
        _appSummary = appSummary;
        _updateTargets = updateTargets;
        _updateInterfaces = updateInterfaces;

        // §24.2（11）：备注在别处增删（含另一个页面的字节视图）时增量刷新，不重载整页
        _events?.Subscribe<NoteChanged>((change, _) =>
        {
            NotesChanged?.Invoke(this, change);
            return ValueTask.CompletedTask;
        });
        StartCommand = new AsyncCommand(() => StartAsync(), () => !IsCapturing && _interfacesAvailable);
        StopCommand = new AsyncCommand(() => StopAsync());
    }

    /// <summary>可用网卡。</summary>
    public ObservableCollection<NetworkInterfaceDto> Interfaces { get; } = [];

    /// <summary>运行中的应用（按应用抓包用）。</summary>
    public ObservableCollection<RunningAppDto> RunningApps { get; } = [];

    /// <summary>
    /// 实时包表（增量追加，直接绑定 <see cref="PacketRowDto"/>）。
    /// F299：改用 <see cref="BatchObservableCollection{T}"/>（30 Hz 合并刷新）——轮询一轮的 N 条新包合并成 1 条通知，
    /// 由 <see cref="PollAsync"/> / <see cref="ApplyDisplayFilterAsync"/> / <see cref="ClearPackets"/> 在批次结束时显式冲刷。
    /// </summary>
    public BatchObservableCollection<PacketRowDto> Packets { get; } = [];

    /// <summary>抓包来源模式：网卡 / 应用。</summary>
    public IReadOnlyList<string> Modes { get; } = ["网卡", "应用"];

    /// <summary>开始抓包。</summary>
    public AsyncCommand StartCommand { get; }

    /// <summary>停止抓包。</summary>
    public AsyncCommand StopCommand { get; }

    /// <summary>当前模式。</summary>
    public string SelectedMode
    {
        get => _selectedMode;
        set
        {
            if (SetProperty(ref _selectedMode, value ?? "网卡"))
            {
                OnPropertyChanged(nameof(IsAppMode));
            }
        }
    }

    /// <summary>是否按应用抓包。</summary>
    public bool IsAppMode => string.Equals(_selectedMode, "应用", StringComparison.Ordinal);

    /// <summary>
    /// 最近一次实时抓包所属通道（<c>网卡通道</c> / <c>应用通道</c>）。会话管理、配置等非通道页的页脚与状态栏
    /// 用它显示“这次抓包到底走的哪个通道”，避免从应用抓包切到会话管理后被一律显示成「网卡通道」。
    /// </summary>
    public string LastCaptureChannel => _lastCaptureChannel;

    /// <summary>选中网卡（F199 桌面多选入口：按选择顺序，可同时选多张走多源归并采集）。</summary>
    public IReadOnlyList<NetworkInterfaceDto> SelectedInterfaces => _selectedInterfaces;

    /// <summary>主选网卡（已选列表第一张）；赋值等价于把选择重置为单张（<c>null</c> 清空）。</summary>
    public NetworkInterfaceDto? SelectedInterface
    {
        get => _selectedInterfaces.Count == 0 ? null : _selectedInterfaces[0];
        set
        {
            _selectedInterfaces.Clear();
            if (value is not null)
            {
                _selectedInterfaces.Add(value);
            }

            OnPropertyChanged(nameof(SelectedInterface));
            OnPropertyChanged(nameof(SelectedInterfaces));
        }
    }

    /// <summary>
    /// 切换一张网卡的选中状态（目标条 chip 点击）：已选则移除、未选则追加。
    /// 只剩一张时不移除——空选择会退回「自动选首选网卡」，界面上更难理解。
    /// </summary>
    public void ToggleInterfaceSelection(NetworkInterfaceDto iface)
    {
        ArgumentNullException.ThrowIfNull(iface);
        var index = _selectedInterfaces.FindIndex(item => string.Equals(item.Id, iface.Id, StringComparison.Ordinal));
        if (index >= 0)
        {
            if (_selectedInterfaces.Count == 1)
            {
                return;
            }

            _selectedInterfaces.RemoveAt(index);
        }
        else
        {
            _selectedInterfaces.Add(iface);
        }

        OnPropertyChanged(nameof(SelectedInterface));
        OnPropertyChanged(nameof(SelectedInterfaces));
    }

    /// <summary>
    /// 网卡 chip 点击入口（F199 网卡增减热更新）：抓包进行中切换网卡会热增删该采集源（不中断会话），
    /// 其余场景只改启动前的选择。至少保留一张网卡，移除最后一张时直接忽略。
    /// </summary>
    public async Task ToggleInterfaceDuringCaptureAsync(NetworkInterfaceDto iface)
    {
        ArgumentNullException.ThrowIfNull(iface);
        var selected = _selectedInterfaces.Exists(item => string.Equals(item.Id, iface.Id, StringComparison.Ordinal));
        if (selected && _selectedInterfaces.Count == 1)
        {
            return;
        }

        var attach = !selected;
        ToggleInterfaceSelection(iface);

        // 非抓包中 / 应用模式 / 未接入用例：只改选择，不下发热更新。
        if (_updateInterfaces is null || !IsCapturing || IsAppMode || _sessionId is not { } sessionId)
        {
            return;
        }

        var result = await _updateInterfaces.ExecuteAsync(sessionId, iface.Id, attach, CancellationToken.None);
        if (result.IsSuccess)
        {
            StatusText = string.Create(
                CultureInfo.InvariantCulture,
                $"{(attach ? "已加入" : "已移除")}采集网卡：{iface.Name} · 会话 {sessionId} · 已有包与序号不变（当前 {_selectedInterfaces.Count} 张）");
            return;
        }

        // 失败时回滚界面选择，避免 chip 显示与实际采集源不一致。
        ToggleInterfaceSelection(iface);
        StatusText = $"失败：{(attach ? "加入" : "移除")}采集网卡：{result.Error?.Message ?? "未知错误"}";
    }

    /// <summary>选中应用（运行中应用单选；修改后清空选择器确认的待启动范围，避免两种来源并存）。</summary>
    public RunningAppDto? SelectedApp
    {
        get => _selectedApp;
        set
        {
            if (SetProperty(ref _selectedApp, value) && _pendingSelection is not null)
            {
                // 单选覆盖多选：用户重新点了运行中应用 chip，旧的待启动范围作废。
                _pendingSelection = null;
                OnPropertyChanged(nameof(AppSelection));
                OnPropertyChanged(nameof(HasAppSelection));
                OnPropertyChanged(nameof(AppSelectionText));
            }
        }
    }

    /// <summary>启动前由应用选择器确认的完整选择（可空；非空时按应用抓包采用该范围，覆盖单选 <see cref="SelectedApp"/>）。</summary>
    public AppCaptureSelection? AppSelection => _pendingSelection;

    /// <summary>是否已有选择器确认的待启动范围。</summary>
    public bool HasAppSelection => _pendingSelection is not null;

    /// <summary>待启动范围摘要（目标数 / 含子进程 / 排除项数）；未选择时为空串。</summary>
    public string AppSelectionText
    {
        get
        {
            if (_pendingSelection is not { } selection)
            {
                return string.Empty;
            }

            var targets = (selection.Selectors?.Count ?? 0) + (selection.AppIds?.Count ?? 0);
            var excludes = (selection.ExcludeSelectors?.Count ?? 0) + (selection.ExcludeAppIds?.Count ?? 0);
            var text = $"已选 {targets.ToString(CultureInfo.InvariantCulture)} 个目标";
            if (selection.IncludeChildren)
            {
                text += " · 含子进程";
            }

            if (excludes > 0)
            {
                text += $" · 排除 {excludes.ToString(CultureInfo.InvariantCulture)} 项";
            }

            return text;
        }
    }

    /// <summary>应用应用选择器的确认结果作为下次启动的目标范围（清空单选应用；传 <c>null</c> 清除待启动范围）。</summary>
    public void ApplyAppSelection(AppCaptureSelection? selection)
    {
        _pendingSelection = selection;
        if (selection is not null && _selectedApp is not null)
        {
            _selectedApp = null;
            OnPropertyChanged(nameof(SelectedApp));
        }

        OnPropertyChanged(nameof(AppSelection));
        OnPropertyChanged(nameof(HasAppSelection));
        OnPropertyChanged(nameof(AppSelectionText));
    }

    /// <summary>BPF 过滤表达式（空表示不过滤）。</summary>
    public string BpfFilter
    {
        get => _bpfFilter;
        set => SetProperty(ref _bpfFilter, value ?? string.Empty);
    }

    /// <summary>显示过滤表达式输入（协议/字段语法，空表示不过滤）；经 <see cref="ApplyDisplayFilterAsync"/> 生效。</summary>
    public string DisplayFilter
    {
        get => _displayFilter;
        set => SetProperty(ref _displayFilter, value ?? string.Empty);
    }

    /// <summary>包数上限（空表示不限）。</summary>
    public string MaxPacketsText
    {
        get => _maxPacketsText;
        set => SetProperty(ref _maxPacketsText, value ?? string.Empty);
    }

    /// <summary>是否随抓包启动本地代理（HTTP 正向代理 + CONNECT 透传），抓包结束时自动停止。</summary>
    public bool ProxyEnabled
    {
        get => _proxyEnabled;
        set
        {
            if (SetProperty(ref _proxyEnabled, value) && !value)
            {
                SystemProxyEnabled = false;
            }
        }
    }

    /// <summary>代理监听端口（1–65535）。</summary>
    public string ProxyPortText
    {
        get => _proxyPortText;
        set => SetProperty(ref _proxyPortText, value ?? string.Empty);
    }

    /// <summary>是否把系统代理指向本次代理端口（抓包结束时自动还原）。</summary>
    public bool SystemProxyEnabled
    {
        get => _systemProxyEnabled;
        set => SetProperty(ref _systemProxyEnabled, value);
    }

    /// <summary>底部状态文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>协议树详情文本。</summary>
    public string DetailText
    {
        get => _detailText;
        private set => SetProperty(ref _detailText, value);
    }

    /// <summary>协议树结构化详情（详情坞折叠树用）；无详情时为 <c>null</c>。</summary>
    public PacketDetailDto? DetailDto { get; private set; }

    /// <summary>包表当前选中行。</summary>
    public PacketRowDto? SelectedPacket
    {
        get => _selectedPacket;
        set => SetProperty(ref _selectedPacket, value);
    }

    /// <summary>是否正在抓包。</summary>
    public bool IsCapturing
    {
        get => _isCapturing;
        private set
        {
            if (SetProperty(ref _isCapturing, value))
            {
                StartCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>当前会话 ID（抓包开始后由会话列表探测得到）。</summary>
    public long? SessionId
    {
        get => _sessionId;
        internal set => SetProperty(ref _sessionId, value);
    }

    /// <summary>抓包线程已回调的包数（只读计数，用于状态栏）。</summary>
    public long SeenCount => Interlocked.Read(ref _seen);

    /// <summary>统计文本：已入库包数 / 表格行数。</summary>
    public string StatisticsText => $"已采集 {SeenCount} 包 · 表内 {Packets.Count} 行";

    /// <summary>抓包驱动状态说明（不可用时给出原因，而不是静默禁用）。</summary>
    public string DriverText => _interfacesAvailable
        ? $"抓包驱动可用 · {Interfaces.Count} 个接口"
        : "抓包驱动不可用（需要 Npcap + 管理员权限）";

    /// <summary>加载网卡与应用列表；驱动不可用时给出原因而不是抛异常。</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        try
        {
            await LoadInterfacesAsync(preserveSelection: false, ct).ConfigureAwait(true);
            await RefreshAppsAsync(ct).ConfigureAwait(true);
            StartCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(DriverText));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：加载抓包环境异常：{ex.Message}";
        }
    }

    /// <summary>
    /// 刷新网卡列表并保留当前选择（按 Id 匹配；已消失的网卡从选择中移除，全部消失时回落到主选 / 在线 / 第一张）。
    /// 列表刷新入口（网卡选择列表「刷新」）专用，避免 <see cref="LoadAsync"/> 把多选重置回主选网卡。
    /// </summary>
    public async Task RefreshInterfacesAsync(CancellationToken ct = default)
    {
        var previous = _selectedInterfaces.Select(item => item.Id).ToList();
        try
        {
            await LoadInterfacesAsync(preserveSelection: true, ct).ConfigureAwait(true);
            var restored = new List<NetworkInterfaceDto>(previous.Count);
            foreach (var id in previous)
            {
                var match = Interfaces.FirstOrDefault(item => string.Equals(item.Id, id, StringComparison.Ordinal));
                if (match is not null)
                {
                    restored.Add(match);
                }
            }

            if (restored.Count > 0)
            {
                _selectedInterfaces.Clear();
                _selectedInterfaces.AddRange(restored);
                OnPropertyChanged(nameof(SelectedInterface));
                OnPropertyChanged(nameof(SelectedInterfaces));
            }
            else if (previous.Count > 0 && Interfaces.Count > 0)
            {
                // 已选网卡全部消失：回落到主选 / 在线 / 第一张。
                SelectedInterface = Interfaces.FirstOrDefault(item => item.IsPrimary)
                    ?? Interfaces.FirstOrDefault(item => item.IsUp)
                    ?? Interfaces.FirstOrDefault();
            }

            StartCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(DriverText));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：加载抓包环境异常：{ex.Message}";
        }
    }

    /// <summary>重载网卡列表（<paramref name="preserveSelection"/> 为 true 时不动当前选择，由调用方回填）。</summary>
    private async Task LoadInterfacesAsync(bool preserveSelection, CancellationToken ct)
    {
        var interfaces = await _interfaces.ExecuteAsync(ct).ConfigureAwait(true);
        Interfaces.Clear();
        _interfacesAvailable = interfaces.IsSuccess && interfaces.Value is { Available: true };
        if (interfaces.IsSuccess && interfaces.Value is { } list)
        {
            foreach (var item in list.Items)
            {
                Interfaces.Add(item);
            }

            if (!preserveSelection)
            {
                SelectedInterface = Interfaces.FirstOrDefault(item => item.IsPrimary)
                    ?? Interfaces.FirstOrDefault(item => item.IsUp)
                    ?? Interfaces.FirstOrDefault();
            }

            StatusText = _interfacesAvailable
                ? $"发现 {Interfaces.Count} 个可抓包接口"
                : $"抓包不可用：{list.UnavailableReason ?? "未检测到抓包驱动"}";
        }
        else
        {
            StatusText = $"失败：列出网卡：{interfaces.Error?.Message ?? "未知错误"}";
        }
    }

    /// <summary>刷新运行中应用列表（只重载应用候选，不影响网卡选择）。</summary>
    public async Task RefreshAppsAsync(CancellationToken ct = default)
    {
        try
        {
            var apps = await _apps.ExecuteAsync(ct).ConfigureAwait(true);
            RunningApps.Clear();
            if (apps.IsSuccess && apps.Value is { } appList)
            {
                foreach (var item in appList.Items)
                {
                    RunningApps.Add(item);
                }
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：加载运行中应用异常：{ex.Message}";
        }
    }

    /// <summary>安装根 CA 到当前用户信任库（HTTPS 解密前提，幂等）；结果显示在状态栏。</summary>
    public async Task InstallCertificateAsync()
    {
        if (_certificate is null)
        {
            StatusText = "失败：当前宿主未提供证书服务。";
            return;
        }

        var result = await _certificate.ExecuteAsync(install: true, machineScope: false, exportPath: null, CancellationToken.None).ConfigureAwait(true);
        StatusText = result.IsSuccess
            ? result.Value!.Trusted
                ? "根证书：已信任，HTTPS 解密可用。"
                : $"根证书：未信任 · {result.Value!.Warning}"
            : $"失败：{result.Error!.Message}";
    }

    /// <summary>开始抓包；抓包一直到停止或达到上限才返回（<see cref="StartCommand"/> 因此保持禁用）。</summary>
    public async Task StartAsync(CancellationToken ct = default)
    {
        if (IsCapturing)
        {
            return;
        }

        // 先校验用户输入，再检查运行环境：输入错误与是否有 Npcap 无关，CI 上也要能给出对应提示
        if (!TryParseMaxPackets(out var maxPackets))
        {
            StatusText = $"失败：包数上限必须是正整数：{MaxPacketsText}";
            return;
        }

        if (IsAppMode && SelectedApp is null && _pendingSelection is null)
        {
            StatusText = "失败：按应用抓包需要先选择一个应用（可点击「选择应用…」多选）。";
            return;
        }

        ProxyOptionsDto? proxy = null;
        if (ProxyEnabled)
        {
            if (!int.TryParse(ProxyPortText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var proxyPort)
                || proxyPort is < 1 or > 65535)
            {
                StatusText = $"失败：代理端口必须是 1–65535 的整数：{ProxyPortText}";
                return;
            }

            proxy = new ProxyOptionsDto(Port: proxyPort);
        }

        if (!_interfacesAvailable)
        {
            StatusText = "失败：抓包驱动不可用（需要安装 Npcap 并以管理员身份运行）。";
            return;
        }

        var request = BuildStartRequest(proxy, maxPackets);

        // 抓包会话由后台服务在启动后创建：先记下当前最大会话 ID，轮询只认比它更新的会话，
        // 否则启动瞬间的轮询可能锁到上一会话，把旧会话的包混进本次抓包。
        _sessionBaseline = await ReadSessionBaselineAsync(ct).ConfigureAwait(true);

        // 通道在启动时定格：之后即使切到会话管理 / 配置页（或切回网卡页改了模式选择），页脚仍如实反映本次会话所属通道。
        _lastCaptureChannel = IsAppMode ? "应用通道" : "网卡通道";
        OnPropertyChanged(nameof(LastCaptureChannel));
        _lastSequence = 0;
        _seen = 0;
        SessionId = null;
        Packets.Clear();
        Packets.Flush();
        DetailDto = null;
        DetailText = "抓包进行中，选择包表中的一行查看协议树。";
        IsCapturing = true;
        StatusText = "抓包中…点击「停止」结束";

        // 只保存取消动作，不长期持有 CTS（避免 CA1001 与泄漏）
        using var cts = new CancellationTokenSource();
        _cancel = cts.Cancel;
        var token = cts.Token;
        try
        {
            var result = await _capture.ExecuteAsync(request, OnPacket, token).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：启动抓包：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            var finishedSessionId = result.Value.SessionId;
            if (SessionId != finishedSessionId)
            {
                // 轮询没有锁到本次会话（或锁到了别的会话）：丢弃已有行，按本次会话整量重载
                SessionId = finishedSessionId;
                _lastSequence = 0;
                await ReloadAllAsync(finishedSessionId, NormalizeFilter(_appliedFilter), CancellationToken.None).ConfigureAwait(true);
            }
            else
            {
                SessionId = finishedSessionId;
            }

            StatusText = string.Create(
                CultureInfo.InvariantCulture,
                $"抓包结束：会话 {result.Value.SessionId}「{result.Value.Name}」{result.Value.PacketCount} 包 / {result.Value.ByteCount} 字节，用时 {result.Value.ElapsedSeconds:0.0}s");
            if (result.Value.Proxy?.Warning is { Length: > 0 } proxyWarning)
            {
                StatusText += $" · 代理提示：{proxyWarning}";
            }

            if (result.Value.Proxy?.Recording is { } recording)
            {
                StatusText += string.Create(
                    CultureInfo.InvariantCulture,
                    $" · 代理明文：会话 {recording.SessionId}，连接 {recording.Connections}（解密 {recording.DecryptedConnections}，HTTP/2 {recording.Http2Connections}），包 {recording.Packets}，HTTP 事务 {recording.Exchanges}（HTTP/2 {recording.Http2Exchanges}，WS 消息 {recording.WebSocketMessages}）");
            }

            if (IsAppMode && _appSummary is not null)
            {
                var summary = await _appSummary.ExecuteAsync(
                    new GetAppCaptureSummaryQuery(result.Value.SessionId, IncludeInstances: true),
                    CancellationToken.None).ConfigureAwait(true);
                if (summary.IsSuccess && summary.Value is { } appSummary)
                {
                    if (appSummary.Apps.Count > 0)
                    {
                        var brief = string.Join("，", appSummary.Apps.Take(3).Select(entry => $"{entry.Name} {entry.PacketCount} 包 / {entry.FlowCount} 流"));
                        StatusText += $" · 应用归属：{appSummary.Apps.Count} 个应用（{brief}）· 未归属 {appSummary.Stats.UnattributedPackets} 包";
                    }
                    else if (appSummary.Warnings.Count > 0)
                    {
                        StatusText += $" · 应用归属：{appSummary.Warnings[0]}";
                    }
                }
                else if (summary.Error is { } summaryError)
                {
                    StatusText += $" · 应用归属汇总失败：{summaryError.Message}";
                }
            }
        }
        catch (OperationCanceledException)
        {
            StatusText = string.Create(CultureInfo.InvariantCulture, $"已停止抓包：本次采集 {SeenCount} 包");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：抓包异常：{ex.Message}";
        }
        finally
        {
            IsCapturing = false;
            _cancel = null;
        }

        // 收尾：把最后一批包拉进表格；超出单页时继续按游标取，避免高速抓包漏掉尾部
        do
        {
            if (SessionId is null && !await TryLatchSessionAsync(CancellationToken.None).ConfigureAwait(true))
            {
                break;
            }
        }
        while (SessionId is { } tailSessionId && await PollOnceAsync(tailSessionId, CancellationToken.None).ConfigureAwait(true));
    }

    /// <summary>停止抓包（取消后台任务，状态由 <see cref="StartAsync"/> 收尾）。</summary>
    public async Task StopAsync(CancellationToken ct = default)
    {
        if (!IsCapturing)
        {
            return;
        }

        _cancel?.Invoke();
        await Task.Yield();
    }

    /// <summary>
    /// 抓包进行中把有效目标切换为当前选中的应用（会话中热更新：不停止抓包、不改变已有包与序号）。
    /// 仅在按应用抓包进行中且已选中应用时可用；失败原因写入状态栏。
    /// </summary>
    public async Task UpdateTargetsToSelectedAppAsync()
    {
        if (!IsCapturing || SessionId is not { } sessionId || !IsAppMode || SelectedApp is not { } app)
        {
            StatusText = "失败：仅在按应用抓包进行中且已选择应用时可更新目标。";
            return;
        }

        if (_updateTargets is null)
        {
            StatusText = "失败：当前宿主未接入目标热更新用例。";
            return;
        }

        var result = await _updateTargets.ExecuteAsync(
            new UpdateCaptureTargetsCommand(
                SessionId: sessionId,
                Selectors: [$"pid:{app.Pid.ToString(CultureInfo.InvariantCulture)}"]),
            CancellationToken.None).ConfigureAwait(true);
        if (!result.IsSuccess || result.Value is null)
        {
            StatusText = $"失败：更新抓包目标：{result.Error?.Message ?? "未知错误"}";
            return;
        }

        var scope = result.Value.Scope;
        StatusText = $"目标已更新：会话 {sessionId} · {scope.Targets.Count} 个目标（{app.Name}）· 已有包与序号不变";
    }

    /// <summary>
    /// 按当前界面状态构造启动请求（测试可见）：应用模式优先采用选择器确认的完整待启动范围
    /// （Selectors / AppIds / 排除项 / IncludeChildren）；未确认时回退为选中的单个运行中应用（固定 PID 实例）。
    /// </summary>
    /// <param name="proxy">随抓包启动的代理配置（可空）。</param>
    /// <param name="maxPackets">包数上限（可空）。</param>
    internal StartCaptureRequestDto BuildStartRequest(ProxyOptionsDto? proxy, long? maxPackets)
    {
        IReadOnlyList<string>? apps = null;
        IReadOnlyList<string>? appIds = null;
        IReadOnlyList<string>? excludeApps = null;
        IReadOnlyList<string>? excludeAppIds = null;
        var includeChildren = false;
        if (IsAppMode)
        {
            if (_pendingSelection is { } selection)
            {
                apps = selection.Selectors;
                appIds = selection.AppIds;
                excludeApps = selection.ExcludeSelectors;
                excludeAppIds = selection.ExcludeAppIds;
                includeChildren = selection.IncludeChildren;
            }
            else if (SelectedApp is { } app)
            {
                // 固定选中进程实例（PID 复用由启动时间拦截）：纯数字选择器会被解析为列表中序号而非 PID。
                apps = [$"pid:{app.Pid.ToString(CultureInfo.InvariantCulture)}"];
            }
        }

        return new StartCaptureRequestDto(
            Interface: IsAppMode ? null : SelectedInterface?.Id,
            // 内核 BPF 仅属于网卡工作台：应用模式若沿用残留 BPF（例如网卡页输入过 udp port 53 后切页），
            // 目标应用的流量会在内核态被整段滤掉，界面表现为“已采集 0 包”。
            BpfFilter: IsAppMode || string.IsNullOrWhiteSpace(BpfFilter) ? null : BpfFilter.Trim(),
            MaxPackets: maxPackets,
            Apps: apps,
            IncludeChildren: includeChildren,
            Proxy: proxy,
            EnableSystemProxy: proxy is not null && SystemProxyEnabled,
            ExcludeApps: excludeApps,
            AppIds: appIds,
            ExcludeAppIds: excludeAppIds,
            // F199：网卡模式下多选（>1）走多源归并，单张仍用 Interface 走原链路。
            Interfaces: !IsAppMode && _selectedInterfaces.Count > 1
                ? _selectedInterfaces.Select(item => item.Id).ToArray()
                : null);
    }

    /// <summary>清空当前表格显示（只影响界面行，不删除会话库中已落库的包）。</summary>
    public void ClearPackets()
    {
        Packets.Clear();
        Packets.Flush();
        SelectedPacket = null;
        DetailDto = null;
        DetailText = "选择包表中的一行查看协议树。";
        StatusText = "已清空表格显示（会话库中的包不受影响）";
        OnPropertyChanged(nameof(SeenCount));
        OnPropertyChanged(nameof(StatisticsText));
    }

    /// <summary>重新开始：停止当前抓包（如有），等待收尾后按当前参数重新启动。</summary>
    public async Task RestartAsync(CancellationToken ct = default)
    {
        if (IsCapturing)
        {
            _cancel?.Invoke();
            for (var i = 0; i < 100 && IsCapturing; i++)
            {
                await Task.Delay(50, ct).ConfigureAwait(true);
            }

            // 让上一次 StartAsync 的收尾拉取先完成，避免旧会话的尾包混入新会话
            await Task.Delay(150, ct).ConfigureAwait(true);
        }

        await StartAsync(ct).ConfigureAwait(true);
    }

    /// <summary>增量拉取一轮新包（界面用 500ms 定时器驱动；停机后会再调用一次收尾）。</summary>
    public async Task PollAsync(CancellationToken ct = default)
    {
        if (SessionId is null && !await TryLatchSessionAsync(ct).ConfigureAwait(true))
        {
            return;
        }

        if (SessionId is { } sessionId)
        {
            await PollOnceAsync(sessionId, ct).ConfigureAwait(true);
        }
    }

    /// <summary>按游标取一页实时包；返回是否还有更多页。</summary>
    private async Task<bool> PollOnceAsync(long sessionId, CancellationToken ct)
    {
        try
        {
            var result = await _query.ExecuteAsync(
                sessionId,
                _lastSequence == 0 ? null : _lastSequence,
                LivePageSize,
                filterExpression: NormalizeFilter(_appliedFilter),
                ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：拉取实时包：{result.Error?.Message ?? "未知错误"}";
                return false;
            }

            // F299：整批追加后再显式冲刷——一轮轮询的 N 条新包只发一条多元素 Add 通知。
            Packets.AddRange(result.Value.Items);
            Packets.Flush();
            foreach (var row in result.Value.Items)
            {
                if (row.Sequence > _lastSequence)
                {
                    _lastSequence = row.Sequence;
                }
            }

            OnPropertyChanged(nameof(SeenCount));
            OnPropertyChanged(nameof(StatisticsText));
            return result.Value.HasMore && result.Value.Items.Count > 0;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：拉取实时包异常：{ex.Message}";
            return false;
        }
    }

    /// <summary>
    /// 应用 <see cref="DisplayFilter"/> 到当前会话：重查包表并替换显示行；空表达式恢复全量。
    /// 失败时保留上一次生效的表达式与包表，只回写状态文本。
    /// </summary>
    /// <param name="ct">取消令牌。</param>
    public async Task ApplyDisplayFilterAsync(CancellationToken ct = default)
    {
        if (SessionId is not { } sessionId)
        {
            StatusText = "失败：尚未开始抓包，无法应用显示过滤器。";
            return;
        }

        var expression = NormalizeFilter(DisplayFilter);
        try
        {
            // 过滤 / 清除后要恢复「整个匹配集」，不能只取一页（LivePageSize=200）：
            // 逐页游标拉全（每页最多 2000），否则总包数与分页在第 1 页外全部丢失。
            var fetched = await FetchAllAsync(sessionId, expression, ct).ConfigureAwait(true);
            if (!fetched.Ok)
            {
                StatusText = $"失败：应用显示过滤器：{fetched.Error}";
                return;
            }

            _appliedFilter = expression ?? string.Empty;
            Packets.Clear();
            _lastSequence = 0;

            // F299：清空 + 整批追加合并为一次刷新（Reset 语义），然后显式冲刷。
            Packets.AddRange(fetched.Rows);
            Packets.Flush();
            foreach (var row in fetched.Rows)
            {
                if (row.Sequence > _lastSequence)
                {
                    _lastSequence = row.Sequence;
                }
            }

            SelectedPacket = null;
            OnPropertyChanged(nameof(SeenCount));
            OnPropertyChanged(nameof(StatisticsText));
            StatusText = expression is null
                ? $"已清除显示过滤器：表内 {Packets.Count} 行"
                : $"显示过滤器“{expression}”生效：表内 {Packets.Count} 行";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：应用显示过滤器异常：{ex.Message}";
        }
    }

    private static string? NormalizeFilter(string? expression)
    {
        var trimmed = expression?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>逐页按游标拉取某会话符合表达式的全部包（每页最多 <see cref="FilterPageSize"/>）。</summary>
    private async Task<(bool Ok, string? Error, List<PacketRowDto> Rows)> FetchAllAsync(long sessionId, string? expression, CancellationToken ct)
    {
        var rows = new List<PacketRowDto>();
        long? cursor = null;
        while (true)
        {
            var result = await _query.ExecuteAsync(sessionId, cursor, FilterPageSize, expression, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                return (false, result.Error?.Message ?? "未知错误", rows);
            }

            rows.AddRange(result.Value.Items);
            if (!result.Value.HasMore || result.Value.Items.Count == 0)
            {
                return (true, null, rows);
            }

            cursor = result.Value.NextAfterSequence;
        }
    }

    /// <summary>按整量结果替换包表（会话切换 / 收尾兜底用）：保留当前生效的显示过滤器。</summary>
    private async Task ReloadAllAsync(long sessionId, string? expression, CancellationToken ct)
    {
        var fetched = await FetchAllAsync(sessionId, expression, ct).ConfigureAwait(true);
        if (!fetched.Ok)
        {
            StatusText = $"失败：加载包表：{fetched.Error}";
            return;
        }

        Packets.Clear();
        _lastSequence = 0;
        Packets.AddRange(fetched.Rows);
        Packets.Flush();
        foreach (var row in fetched.Rows)
        {
            if (row.Sequence > _lastSequence)
            {
                _lastSequence = row.Sequence;
            }
        }

        OnPropertyChanged(nameof(SeenCount));
        OnPropertyChanged(nameof(StatisticsText));
    }

    /// <summary>读取当前已有会话的最大 ID；读不到时返回 <see cref="long.MaxValue"/>（不抢先锁会话）。</summary>
    private async Task<long> ReadSessionBaselineAsync(CancellationToken ct)
    {
        var sessions = await _listSessions.ExecuteAsync(ct).ConfigureAwait(true);
        if (!sessions.IsSuccess || sessions.Value is not { Count: > 0 } list)
        {
            return long.MaxValue;
        }

        var max = 0L;
        foreach (var session in list)
        {
            if (session.Id > max)
            {
                max = session.Id;
            }
        }

        return max;
    }

    /// <summary>读取当前选中包的协议树。</summary>
    public async Task InspectSelectedAsync(CancellationToken ct = default)
    {
        if (SelectedPacket is not { } packet)
        {
            StatusText = "失败：请先在包表中选择一行。";
            return;
        }

        try
        {
            var result = await _detail.ExecuteAsync(packet.Id, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：读取包详情：{result.Error?.Message ?? "未知错误"}";
                DetailDto = null;
                return;
            }

            DetailDto = result.Value;
            DetailText = _presentation.FormatDetail(result.Value);
            StatusText = $"包 #{result.Value.Sequence}：{result.Value.TopProtocol}/{result.Value.AppProtocol}，{result.Value.CapturedLength} 字节";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取包详情异常：{ex.Message}";
        }
    }

    /// <summary>读取指定包指定来源的字节 Hex（详情坞字节查看器用）；失败时回写状态文本并返回 <c>null</c>。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="maxBytes">最多返回的字节数（缺省 <see cref="HexDumpFormatter.MaxBytes"/>）。</param>
    /// <param name="source">字节来源（缺省原始帧）。</param>
    /// <param name="offset">窗口起点（字节，相对来源起点）。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<PacketHexDto?> LoadPacketHexAsync(long packetId, int maxBytes = HexDumpFormatter.MaxBytes, ByteViewSource source = ByteViewSource.RawFrame, int offset = 0, CancellationToken ct = default)
    {
        try
        {
            var result = await _packetHex.ExecuteAsync(packetId, maxBytes, ct, source, offset).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：读取包字节：{result.Error?.Message ?? "未知错误"}";
                return null;
            }

            return result.Value;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取包字节异常：{ex.Message}";
            return null;
        }
    }

    private void OnPacket(NetLens.Kernel.Models.PacketRecord record) => Interlocked.Increment(ref _seen);

    /// <summary>读取「包 + 字节来源」的选区备注（失败返回空列表，不打断字节视图）。</summary>
    /// <param name="packetId">包 ID。</param>
    /// <param name="source">字节来源。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<IReadOnlyList<PacketNote>> LoadPacketNotesAsync(long packetId, ByteViewSource source, CancellationToken ct = default)
    {
        if (_notes is null)
        {
            return [];
        }

        try
        {
            var result = await _notes.ListAsync(packetId, source, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：读取备注：{result.Error?.Message ?? "未知错误"}";
                return [];
            }

            return result.Value;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取备注异常：{ex.Message}";
            return [];
        }
    }

    /// <summary>添加选区备注；成功返回 <c>null</c>，失败返回原因（编辑条保留草稿）。</summary>
    /// <param name="anchor">锚点（包 + 来源 + 字节区间）。</param>
    /// <param name="text">备注文本。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string?> AddPacketNoteAsync(NoteAnchor anchor, string text, CancellationToken ct = default)
    {
        if (_notes is null)
        {
            return "备注功能未接入。";
        }

        try
        {
            var result = await _notes.AddAsync(anchor, text, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                StatusText = $"失败：添加备注：{result.Error?.Message ?? "未知错误"}";
                return result.Error?.Message ?? "备注保存失败。";
            }

            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：添加备注异常：{ex.Message}";
            return ex.Message;
        }
    }

    /// <summary>备注变更（添加 / 删除）：详情坞据此按「包 + 来源」增量刷新。</summary>
    public event EventHandler<NoteChanged>? NotesChanged;

    /// <summary>删除选区备注；成功返回 <c>null</c>，失败返回原因（由用例给出）。</summary>
    /// <param name="note">要删除的备注。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<string?> RemovePacketNoteAsync(PacketNote note, CancellationToken ct = default)
    {
        if (_notes is null)
        {
            return "备注功能未接入。";
        }

        try
        {
            var result = await _notes.RemoveAsync(note, ct).ConfigureAwait(true);
            if (!result.IsSuccess)
            {
                StatusText = $"失败：删除备注：{result.Error?.Message ?? "未知错误"}";
                return result.Error?.Message ?? "备注删除失败。";
            }

            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：删除备注异常：{ex.Message}";
            return ex.Message;
        }
    }

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    private async Task<bool> TryLatchSessionAsync(CancellationToken ct)
    {
        // 抓包一开始会话就已建好，但用例要到结束才返回会话 ID，所以从会话列表里取比启动基线更新的最新一条
        var sessions = await _listSessions.ExecuteAsync(ct).ConfigureAwait(true);
        if (!sessions.IsSuccess || sessions.Value is not { Count: > 0 } list)
        {
            return false;
        }

        var next = 0L;
        foreach (var session in list)
        {
            if (session.Id > _sessionBaseline && session.Id > next)
            {
                next = session.Id;
            }
        }

        if (next <= 0)
        {
            return false;
        }

        SessionId = next;
        StatusText = $"抓包中…会话 {SessionId}，点击「停止」结束";
        return true;
    }

    private bool TryParseMaxPackets(out long? maxPackets)
    {
        maxPackets = null;
        if (string.IsNullOrWhiteSpace(MaxPacketsText))
        {
            return true;
        }

        if (long.TryParse(MaxPacketsText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0)
        {
            maxPackets = value;
            return true;
        }

        return false;
    }
}

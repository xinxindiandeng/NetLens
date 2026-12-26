namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using NetLens.Kernel.Errors;
using NetLens.Services.LocalServices;

/// <summary>
/// 本地 API 面板视图模型（UI 规范 §26.4.15）：端口 / 仅回环 / 启停、Token（只暴露是否设置，新 Token 仅显示一次）、
/// 端点目录、示例代码（Python / C#）与最近 50 条请求日志（不记载荷与 Token）。
/// </summary>
public sealed class ApiViewModel : ObservableObject
{
    private readonly LocalApiService? _service;

    private string _portText = LocalApiService.DefaultPort.ToString(CultureInfo.InvariantCulture);
    private bool _loopbackOnly = true;
    private bool _isRunning;
    private bool _hasToken;
    private string _tokenText = string.Empty;
    private string _statusText;
    private string _language = "python";
    private string _example = string.Empty;

    /// <summary>构造本地 API 视图模型。</summary>
    /// <param name="service">本地 API 服务（可空表示宿主未装配）。</param>
    public ApiViewModel(LocalApiService? service)
    {
        _service = service;
        _statusText = service is null ? "本地 API 服务未装配（宿主未注册服务）" : "本地 API 服务未启动";
        foreach (var endpoint in LocalApiService.EndpointCatalog)
        {
            Endpoints.Add(endpoint);
        }

        RefreshExample();
    }

    /// <summary>端点目录。</summary>
    public ObservableCollection<ApiEndpointInfo> Endpoints { get; } = [];

    /// <summary>最近请求日志（最新在前，最多 50 条）。</summary>
    public ObservableCollection<ApiRequestLogEntry> Logs { get; } = [];

    /// <summary>端口输入（1024–65535）。</summary>
    public string PortText
    {
        get => _portText;
        set => SetProperty(ref _portText, value ?? string.Empty);
    }

    /// <summary>是否只监听回环地址（默认开；关闭需要显式确认风险）。</summary>
    public bool LoopbackOnly
    {
        get => _loopbackOnly;
        set => SetProperty(ref _loopbackOnly, value);
    }

    /// <summary>是否正在监听。</summary>
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (SetProperty(ref _isRunning, value))
            {
                OnPropertyChanged(nameof(CanStart));
                OnPropertyChanged(nameof(CanStop));
            }
        }
    }

    /// <summary>是否可启动。</summary>
    public bool CanStart => _service is not null && !IsRunning;

    /// <summary>是否可停止。</summary>
    public bool CanStop => _service is not null && IsRunning;

    /// <summary>是否已设置 Token（只回布尔值）。</summary>
    public bool HasToken
    {
        get => _hasToken;
        private set => SetProperty(ref _hasToken, value);
    }

    /// <summary>新生成的 Token（仅生成后显示一次，用于复制；不写入日志）。</summary>
    public string TokenText
    {
        get => _tokenText;
        private set
        {
            if (SetProperty(ref _tokenText, value))
            {
                OnPropertyChanged(nameof(HasTokenText));
            }
        }
    }

    /// <summary>是否有一次性 Token 文本可复制。</summary>
    public bool HasTokenText => !string.IsNullOrEmpty(_tokenText);

    /// <summary>状态文本（失败原因以中文给出）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>示例语言（<c>python</c> / <c>csharp</c>）。</summary>
    public string Language
    {
        get => _language;
        set
        {
            var normalized = string.Equals(value, "csharp", StringComparison.OrdinalIgnoreCase) ? "csharp" : "python";
            if (SetProperty(ref _language, normalized))
            {
                RefreshExample();
            }
        }
    }

    /// <summary>当前示例代码（含端口，不含 Token）。</summary>
    public string Example
    {
        get => _example;
        private set => SetProperty(ref _example, value);
    }

    /// <summary>刷新运行态、请求日志与示例。</summary>
    public void Refresh()
    {
        if (_service is not null)
        {
            IsRunning = _service.IsRunning;
            HasToken = _service.HasToken;
        }

        RefreshLogs();
        RefreshExample();
    }

    /// <summary>启动服务。</summary>
    /// <param name="confirmNonLoopback">关闭「仅回环」时是否已取得用户显式确认（否则拒绝启动）。</param>
    public void Start(bool confirmNonLoopback = false)
    {
        if (_service is null)
        {
            StatusText = "失败：本地 API 服务未装配。";
            return;
        }

        if (!TryParsePort(out var port, out var error))
        {
            StatusText = $"失败：{error}";
            return;
        }

        if (!LoopbackOnly && !confirmNonLoopback)
        {
            StatusText = "失败：关闭「仅回环」会把 API 暴露到局域网，需要显式确认风险后再启动。";
            return;
        }

        try
        {
            var actual = _service.Start(port, LoopbackOnly);
            Refresh();
            StatusText = $"运行中：http://127.0.0.1:{actual}（{(LoopbackOnly ? "仅回环" : "所有网卡")}）";
        }
        catch (NetLensException ex)
        {
            StatusText = $"失败：{ex.Error.Message}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：启动异常：{ex.Message}";
        }
    }

    /// <summary>停止服务（幂等）。</summary>
    public void Stop()
    {
        if (_service is null)
        {
            StatusText = "失败：本地 API 服务未装配。";
            return;
        }

        try
        {
            _service.Stop();
            Refresh();
            StatusText = "已停止（端口已释放）";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：停止异常：{ex.Message}";
        }
    }

    /// <summary>生成新 Token（仅显示一次，之后只暴露是否已设置）。</summary>
    public void GenerateToken()
    {
        if (_service is null)
        {
            StatusText = "失败：本地 API 服务未装配。";
            return;
        }

        TokenText = _service.GenerateToken();
        HasToken = _service.HasToken;
        StatusText = "已生成 Token：仅显示一次，请立即复制；Token 只保存在本次进程内存，重启后失效。";
    }

    /// <summary>清除 Token（清除后请求不再要求鉴权）。</summary>
    public void ClearToken()
    {
        if (_service is null)
        {
            StatusText = "失败：本地 API 服务未装配。";
            return;
        }

        _service.ClearToken();
        HasToken = _service.HasToken;
        TokenText = string.Empty;
        StatusText = "已清除 Token（请求不再要求鉴权）";
    }

    /// <summary>刷新请求日志。</summary>
    public void RefreshLogs()
    {
        Logs.Clear();
        if (_service is null)
        {
            return;
        }

        foreach (var entry in _service.SnapshotLogs())
        {
            Logs.Add(entry);
        }
    }

    /// <summary>刷新示例代码。</summary>
    public void RefreshExample() => Example = _service?.BuildExample(Language) ?? string.Empty;

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>视图层回写状态文本（内部使用）。</summary>
    internal void ReportStatus(string text) => StatusText = text;

    private bool TryParsePort(out int port, out string error)
    {
        if (!int.TryParse(PortText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out port)
            || port is < LocalApiService.MinPort or > LocalApiService.MaxPort)
        {
            error = "端口必须是 1024–65535 的整数。";
            return false;
        }

        error = string.Empty;
        return true;
    }
}

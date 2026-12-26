namespace NetLens.UI;

using System.Collections.ObjectModel;
using System.Globalization;
using NetLens.Kernel.Errors;
using NetLens.Services.LocalServices;

/// <summary>
/// 本地 MCP 面板视图模型（UI 规范 §26.4.18）：启停 JSON-RPC 服务、连接地址、<c>mcp.json</c> 配置片段、
/// 工具清单与本地帮助说明；不直接修改 IDE 配置、不联网。
/// </summary>
public sealed class McpViewModel : ObservableObject
{
    private readonly McpServerService? _service;

    private string _portText = McpServerService.DefaultPort.ToString(CultureInfo.InvariantCulture);
    private bool _isRunning;
    private string _statusText;
    private string _connectionText = "（服务未启动）";
    private string _configJson = string.Empty;

    /// <summary>构造 MCP 视图模型。</summary>
    /// <param name="service">MCP 服务（可空表示宿主未装配）。</param>
    public McpViewModel(McpServerService? service)
    {
        _service = service;
        _statusText = service is null ? "MCP 服务未装配（宿主未注册服务）" : "MCP 服务未启动";
        foreach (var tool in McpServerService.ToolCatalog)
        {
            Tools.Add(tool);
        }

        Refresh();
    }

    /// <summary>内置只读工具清单。</summary>
    public ObservableCollection<McpToolInfo> Tools { get; } = [];

    /// <summary>本地帮助说明（静态文本）。</summary>
    public string HelpText { get; } = McpServerService.HelpText;

    /// <summary>端口输入（1024–65535）。</summary>
    public string PortText
    {
        get => _portText;
        set => SetProperty(ref _portText, value ?? string.Empty);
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

    /// <summary>连接地址（未启动时为提示文本）。</summary>
    public string ConnectionText
    {
        get => _connectionText;
        private set => SetProperty(ref _connectionText, value);
    }

    /// <summary><c>mcp.json</c> 配置片段（未启动时按默认端口生成示例）。</summary>
    public string ConfigJson
    {
        get => _configJson;
        private set => SetProperty(ref _configJson, value);
    }

    /// <summary>状态文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>刷新运行态、连接地址与配置片段。</summary>
    public void Refresh()
    {
        IsRunning = _service?.IsRunning ?? false;
        ConnectionText = _service?.ConnectionUrl ?? "（服务未装配）";
        ConfigJson = _service?.BuildConfigJson() ?? string.Empty;
    }

    /// <summary>启动服务。</summary>
    public void Start()
    {
        if (_service is null)
        {
            StatusText = "失败：MCP 服务未装配。";
            return;
        }

        if (!int.TryParse(PortText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            || port is < McpServerService.MinPort or > McpServerService.MaxPort)
        {
            StatusText = "失败：端口必须是 1024–65535 的整数。";
            return;
        }

        try
        {
            var actual = _service.Start(port);
            Refresh();
            StatusText = $"运行中：http://127.0.0.1:{actual}/mcp（JSON-RPC over HTTP，仅回环）";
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
            StatusText = "失败：MCP 服务未装配。";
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

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>视图层回写状态文本（内部使用）。</summary>
    internal void ReportStatus(string text) => StatusText = text;
}

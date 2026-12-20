namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;

/// <summary>协议工具箱视图模型（TUL-1001）：工具清单 → 输入 → 执行 → 输出，可按包 ID 带入原始字节。</summary>
public sealed class ToolboxViewModel : ObservableObject
{
    private readonly ListProtocolToolsUseCase _listTools;
    private readonly RunProtocolToolUseCase _run;
    private readonly GetPacketHexUseCase _packetHex;

    private ProtocolToolDto? _selectedTool;
    private string _input = string.Empty;
    private string _output = "选择左侧工具，输入内容后点击「执行」。";
    private string _statusText = "工具箱就绪";

    /// <summary>构造工具箱视图模型。</summary>
    public ToolboxViewModel(ListProtocolToolsUseCase listTools, RunProtocolToolUseCase run, GetPacketHexUseCase packetHex)
    {
        ArgumentNullException.ThrowIfNull(listTools);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(packetHex);
        _listTools = listTools;
        _run = run;
        _packetHex = packetHex;
        RunCommand = new AsyncCommand(() => RunAsync(), () => CanRun);
    }

    /// <summary>工具清单（含「规划中」标记，未实现的不可执行）。</summary>
    public ObservableCollection<ProtocolToolDto> Tools { get; } = [];

    /// <summary>执行当前工具。</summary>
    public AsyncCommand RunCommand { get; }

    /// <summary>当前选中的工具。</summary>
    public ProtocolToolDto? SelectedTool
    {
        get => _selectedTool;
        set
        {
            if (SetProperty(ref _selectedTool, value))
            {
                OnPropertyChanged(nameof(InputHint));
                OnPropertyChanged(nameof(CanRun));
                OnPropertyChanged(nameof(SelectedToolState));
                RunCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>当前工具的输入提示。</summary>
    public string InputHint => _selectedTool?.Hint ?? "先选择左侧工具";

    /// <summary>是否可执行（只有已实现的工具可执行）。</summary>
    public bool CanRun => _selectedTool is { Implemented: true };

    /// <summary>选中工具状态文案：可执行 / 规划中。</summary>
    public string SelectedToolState => _selectedTool is null
        ? "未选择"
        : (_selectedTool.Implemented ? "可执行" : "规划中（本轮未实现）");

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>工具输入。</summary>
    public string Input
    {
        get => _input;
        set => SetProperty(ref _input, value ?? string.Empty);
    }

    /// <summary>工具输出。</summary>
    public string Output
    {
        get => _output;
        private set => SetProperty(ref _output, value);
    }

    /// <summary>底部状态文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>加载工具清单（只加载一次即可）。</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        if (Tools.Count > 0)
        {
            return;
        }

        try
        {
            var result = await _listTools.ExecuteAsync(ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：加载工具清单：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            foreach (var tool in result.Value)
            {
                Tools.Add(tool);
            }

            SelectedTool = Tools.FirstOrDefault(tool => tool.Implemented) ?? Tools.FirstOrDefault();
            StatusText = $"共 {Tools.Count} 个工具，已实现 {Tools.Count(tool => tool.Implemented)} 个";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：加载工具清单异常：{ex.Message}";
        }
    }

    /// <summary>执行当前选中工具。</summary>
    public async Task RunAsync(CancellationToken ct = default)
    {
        if (_selectedTool is not { } tool)
        {
            StatusText = "失败：请先选择工具。";
            return;
        }

        if (!tool.Implemented)
        {
            StatusText = $"「{tool.Name}」规划中，本轮未实现。";
            return;
        }

        try
        {
            var result = await _run.ExecuteAsync(tool.Id, Input, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            Output = result.Value.Output;
            StatusText = $"「{tool.Name}」执行完成";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：执行工具异常：{ex.Message}";
        }
    }

    /// <summary>把指定包的原始字节填进输入框（供「带入当前包」）。</summary>
    public async Task<bool> LoadPacketHexAsync(long packetId, CancellationToken ct = default)
    {
        try
        {
            var result = await _packetHex.ExecuteAsync(packetId, GetPacketHexUseCase.DefaultMaxBytes, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：读取包字节：{result.Error?.Message ?? "未知错误"}";
                return false;
            }

            Input = result.Value.Hex;
            StatusText = result.Value.Truncated
                ? $"已带入包 #{result.Value.Sequence} 前 {GetPacketHexUseCase.DefaultMaxBytes} B（共 {result.Value.TotalBytes} B，已截断）"
                : $"已带入包 #{result.Value.Sequence} 全部 {result.Value.TotalBytes} B";
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：读取包字节异常：{ex.Message}";
            return false;
        }
    }
}

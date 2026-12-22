namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;

/// <summary>
/// 解码器视图模型（UI 规范 §26.4.12）：内置可逆编解码器清单 → 选中 → 输入 → 解码 / 编码 → 输出。
/// 仅本地计算，不联网、不执行脚本；不把输入内容写入日志。
/// </summary>
public sealed class DecoderViewModel : ObservableObject
{
    private readonly ListDecodersUseCase _listDecoders;
    private readonly RunDecoderUseCase _runDecoder;

    private DecoderDto? _selectedDecoder;
    private string _input = string.Empty;
    private string _output = "选择左侧解码器，输入内容后点击「解码 >>」或「<< 编码」。";
    private string _statusText = "解码器就绪";

    /// <summary>构造解码器视图模型。</summary>
    public DecoderViewModel(ListDecodersUseCase listDecoders, RunDecoderUseCase runDecoder)
    {
        ArgumentNullException.ThrowIfNull(listDecoders);
        ArgumentNullException.ThrowIfNull(runDecoder);
        _listDecoders = listDecoders;
        _runDecoder = runDecoder;
    }

    /// <summary>内置解码器清单。</summary>
    public ObservableCollection<DecoderDto> Decoders { get; } = [];

    /// <summary>当前选中的解码器。</summary>
    public DecoderDto? SelectedDecoder
    {
        get => _selectedDecoder;
        set
        {
            if (SetProperty(ref _selectedDecoder, value))
            {
                OnPropertyChanged(nameof(CanDecode));
                OnPropertyChanged(nameof(CanEncode));
                OnPropertyChanged(nameof(SelectedDescription));
            }
        }
    }

    /// <summary>当前解码器是否支持解码方向。</summary>
    public bool CanDecode => _selectedDecoder is { CanDecode: true };

    /// <summary>当前解码器是否支持编码方向。</summary>
    public bool CanEncode => _selectedDecoder is { CanEncode: true };

    /// <summary>当前解码器说明。</summary>
    public string SelectedDescription => _selectedDecoder?.Description ?? "先选择左侧解码器";

    /// <summary>测试区输入内容。</summary>
    public string Input
    {
        get => _input;
        set => SetProperty(ref _input, value ?? string.Empty);
    }

    /// <summary>测试区输出内容。</summary>
    public string Output
    {
        get => _output;
        private set => SetProperty(ref _output, value);
    }

    /// <summary>底部状态文本（失败原因含中文说明与出错位置）。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    /// <summary>加载解码器清单（已加载过则跳过）。</summary>
    public Task LoadAsync(CancellationToken ct = default) =>
        Decoders.Count > 0 ? Task.CompletedTask : FetchAsync(ct);

    /// <summary>重新读取解码器清单（「刷新」）。</summary>
    public Task RefreshAsync(CancellationToken ct = default)
    {
        Decoders.Clear();
        SelectedDecoder = null;
        return FetchAsync(ct);
    }

    /// <summary>执行解码（编码形式 → 文本）。</summary>
    public Task DecodeAsync(CancellationToken ct = default) => RunAsync(encode: false, ct);

    /// <summary>执行编码（文本 → 编码形式）。</summary>
    public Task EncodeAsync(CancellationToken ct = default) => RunAsync(encode: true, ct);

    /// <summary>执行单次转换。</summary>
    /// <param name="encode"><c>true</c> 编码，<c>false</c> 解码。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task RunAsync(bool encode, CancellationToken ct = default)
    {
        if (_selectedDecoder is not { } decoder)
        {
            StatusText = "失败：请先选择解码器。";
            return;
        }

        if (encode ? !decoder.CanEncode : !decoder.CanDecode)
        {
            StatusText = $"「{decoder.Name}」不支持{(encode ? "编码" : "解码")}方向。";
            return;
        }

        try
        {
            var result = await _runDecoder.ExecuteAsync(decoder.Id, Input, encode, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            Output = result.Value.Output;
            StatusText = $"「{decoder.Name}」{(encode ? "编码" : "解码")}完成";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：解码异常：{ex.Message}";
        }
    }

    /// <summary>清空输入、输出与状态（不记录输入内容）。</summary>
    public void Clear()
    {
        Input = string.Empty;
        Output = string.Empty;
        StatusText = "已清空";
    }

    /// <summary>视图层捕获到未预期异常时回写状态栏（内部使用）。</summary>
    internal void ReportUnexpected(Exception ex) => StatusText = $"失败：未预期异常：{ex.Message}";

    /// <summary>视图层回写状态文本（内部使用）。</summary>
    internal void ReportStatus(string text) => StatusText = text;

    private async Task FetchAsync(CancellationToken ct)
    {
        try
        {
            var result = await _listDecoders.ExecuteAsync(ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：加载解码器清单：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            foreach (var decoder in result.Value)
            {
                Decoders.Add(decoder);
            }

            SelectedDecoder = Decoders.FirstOrDefault();
            StatusText = $"共 {Decoders.Count} 个内置解码器（本地纯计算，不联网）";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：加载解码器清单异常：{ex.Message}";
        }
    }
}

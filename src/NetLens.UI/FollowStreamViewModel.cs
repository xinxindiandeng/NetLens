namespace NetLens.UI;

using System.Collections.ObjectModel;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Models;
using NetLens.Services.Follow;

/// <summary>
/// 追踪流视图模型：按会话列出流摘要（<see cref="ListFlowsUseCase"/>）→ 追踪选定流（<see cref="FollowFlowUseCase"/>，
/// TCP 双向重组 / UDP 数据报），支持文本与 Hex 两种输出；只编排应用层用例，失败转为状态文本。
/// </summary>
public sealed class FollowStreamViewModel : ObservableObject
{
    private readonly ListFlowsUseCase _listFlows;
    private readonly FollowFlowUseCase _follow;
    private long? _sessionId;
    private FlowSummaryDto? _selectedFlow;
    private string _streamText = string.Empty;
    private string _statusText = "选择一条流后查看重组内容";
    private bool _hexMode;

    /// <summary>构造追踪流视图模型。</summary>
    /// <param name="listFlows">列出会话内流摘要用例。</param>
    /// <param name="follow">追踪指定流用例。</param>
    public FollowStreamViewModel(ListFlowsUseCase listFlows, FollowFlowUseCase follow)
    {
        ArgumentNullException.ThrowIfNull(listFlows);
        ArgumentNullException.ThrowIfNull(follow);
        _listFlows = listFlows;
        _follow = follow;
    }

    /// <summary>当前会话的流摘要列表。</summary>
    public ObservableCollection<FlowSummaryDto> Flows { get; } = [];

    /// <summary>当前会话 ID（未加载为 <c>null</c>）。</summary>
    public long? SessionId
    {
        get => _sessionId;
        private set => SetProperty(ref _sessionId, value);
    }

    /// <summary>当前选中的流。</summary>
    public FlowSummaryDto? SelectedFlow
    {
        get => _selectedFlow;
        set
        {
            if (SetProperty(ref _selectedFlow, value))
            {
                OnPropertyChanged(nameof(SelectedSummary));
            }
        }
    }

    /// <summary>当前流的摘要文本（编号 / 流键 / 应用协议 / 包与字节）。</summary>
    public string SelectedSummary => _selectedFlow is null ? "未选择流" : FormatFlow(_selectedFlow);

    /// <summary>追踪流重组文本（或 Hex 转储）。</summary>
    public string StreamText
    {
        get => _streamText;
        private set => SetProperty(ref _streamText, value ?? string.Empty);
    }

    /// <summary>状态文本（操作结果 / 错误提示）。</summary>
    public string StatusText
    {
        get => _statusText;
        internal set => SetProperty(ref _statusText, value ?? string.Empty);
    }

    /// <summary>是否以 Hex 转储输出（false 为文本）。</summary>
    public bool HexMode
    {
        get => _hexMode;
        set => SetProperty(ref _hexMode, value);
    }

    /// <summary>流摘要单行文本（供列表/标题展示，纯函数可单测）。</summary>
    /// <param name="flow">流摘要。</param>
    public static string FormatFlow(FlowSummaryDto flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        var app = flow.Application == ProtocolId.Unknown ? "未知" : TrafficAnalysis.ProtocolLabel(flow.Application);
        return $"#{flow.FlowId} {flow.FlowKey} · {app} · {flow.Packets} 包 / {flow.Bytes} B";
    }

    /// <summary>加载会话内的流摘要并默认选中第一条。</summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task LoadFlowsAsync(long sessionId, CancellationToken ct = default)
    {
        SessionId = sessionId;
        Flows.Clear();
        SelectedFlow = null;
        StreamText = string.Empty;
        try
        {
            var result = await _listFlows.ExecuteAsync(sessionId, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：列出流：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            foreach (var flow in result.Value)
            {
                Flows.Add(flow);
            }

            SelectedFlow = Flows.FirstOrDefault();
            StatusText = Flows.Count == 0
                ? $"会话 {sessionId} 中没有可追踪的流"
                : $"会话 {sessionId}：{Flows.Count} 条流，选择后查看追踪内容";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：列出流异常：{ex.Message}";
        }
    }

    /// <summary>追踪当前选中的流并更新 <see cref="StreamText"/>。</summary>
    /// <param name="ct">取消令牌。</param>
    public async Task FollowSelectedAsync(CancellationToken ct = default)
    {
        if (SessionId is not { } sessionId)
        {
            StatusText = "失败：尚未加载会话。";
            return;
        }

        if (_selectedFlow is not { } flow)
        {
            StatusText = "失败：请先选择一条流。";
            return;
        }

        try
        {
            var options = new FollowOptions(IncludeHex: HexMode);
            var result = await _follow.ExecuteAsync(sessionId, flow.FlowId, options, ct).ConfigureAwait(true);
            if (!result.IsSuccess || result.Value is null)
            {
                StatusText = $"失败：追踪流：{result.Error?.Message ?? "未知错误"}";
                return;
            }

            var dto = result.Value;
            StreamText = dto.Text;
            var datagrams = dto.DatagramCount > 0 ? $"，数据报 {dto.DatagramCount} 个" : string.Empty;
            StatusText = $"流 #{dto.FlowId}：{dto.PacketCount} 包，正向 {dto.ForwardBytes} B，反向 {dto.ReverseBytes} B，缺口 {dto.GapCount} 个{datagrams}";
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            StatusText = $"失败：追踪流异常：{ex.Message}";
        }
    }
}

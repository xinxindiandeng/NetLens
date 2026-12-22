namespace NetLens.Kernel.Errors;

using NetLens.Kernel.Primitives;

/// <summary>事件码目录：登记已使用的事件码，<see cref="Validate"/> 在单测中断言唯一性与格式。</summary>
public static class LogEventIdRegistry
{
    private static readonly LogEventDescriptor[] Registered =
    [
        new(LogEvents.CaptureSourceOpened, "CAP", LogLevel.Info, "抓包源打开成功：{Source}", false, "Modules.Capture"),
        new(LogEvents.CaptureSourceOpenFailed, "CAP", LogLevel.Error, "抓包源打开失败：{Source} {Reason}", false, "Modules.Capture"),
        new(LogEvents.CaptureBackpressureDrop, "CAP", LogLevel.Warn, "背压丢弃 {Dropped} 包（容量 {Capacity}）", true, "Modules.Capture"),
        new(LogEvents.CaptureSourceRestarted, "CAP", LogLevel.Warn, "抓包源异常退出，准备重启：{Reason}", false, "Modules.Capture"),
        new(LogEvents.CaptureSourceDegraded, "CAP", LogLevel.Error, "抓包源达最大重启次数，会话降级", false, "Modules.Capture"),
        new(LogEvents.DissectionLayer, "DIS", LogLevel.Debug, "逐层解析：{Protocol} @ {Offset}+{Length}", true, "Modules.Dissection"),
        new(LogEvents.DissectorException, "DIS", LogLevel.Warn, "解析器异常：{Dissector} {Reason}", true, "Modules.Dissection"),
        new(LogEvents.DissectorCircuitOpen, "DIS", LogLevel.Warn, "解析器连续失败已熔断：{Dissector}", false, "Modules.Dissection"),
        new(LogEvents.DissectionLimitExceeded, "DIS", LogLevel.Warn, "解析深度/节点超限：{Limit}", false, "Modules.Dissection"),
        new(LogEvents.FlowTableEvicted, "FLW", LogLevel.Info, "流表淘汰 {Count} 条", false, "Modules.Flows"),
        new(LogEvents.FlowReassemblyGap, "FLW", LogLevel.Debug, "重组缺口：{Gap}", true, "Modules.Flows"),
        new(LogEvents.FlowBufferTruncated, "FLW", LogLevel.Warn, "重组缓冲超限截断：{FlowId}", false, "Modules.Flows"),
        new(LogEvents.FlowAssemblyError, "FLW", LogLevel.Warn, "会话拼装异常：{Reason}", false, "Modules.Flows"),
        new(LogEvents.ClassifierException, "CLS", LogLevel.Warn, "分类器异常：{Classifier} {Reason}", true, "Modules.Classification"),
        new(LogEvents.ClassificationRuleLoadFailed, "CLS", LogLevel.Error, "分类/着色规则加载失败：{Reason}", false, "Modules.Classification"),
        new(LogEvents.SessionLifecycle, "STO", LogLevel.Info, "会话{Action}：{SessionId}", false, "Modules.Storage"),
        new(LogEvents.StorageWriteFailed, "STO", LogLevel.Error, "会话写入失败：{Reason}", false, "Modules.Storage"),
        new(LogEvents.StorageDiskFull, "STO", LogLevel.Warn, "磁盘空间不足，停止写入", false, "Modules.Storage"),
        new(LogEvents.StorageRecovered, "STO", LogLevel.Info, "崩溃恢复完成：{Count}", false, "Modules.Storage"),
        new(LogEvents.StorageSessionLimit, "STO", LogLevel.Warn, "会话达到体积上限：{SessionId}", false, "Modules.Storage"),
        new(LogEvents.StorageAuxWriteFailed, "STO", LogLevel.Warn, "辅助表写入失败：{Table}", false, "Modules.Storage"),
        new(LogEvents.PacketDataSaved, "PDT", LogLevel.Info, "保存包数据完成：{Format} {Packets} 包 {Bytes} 字节", false, "Services.PacketData"),
        new(LogEvents.PacketDataRead, "PDT", LogLevel.Info, "读取包数据完成：{Format} {Packets} 包，跳过 {Skipped}", false, "Services.PacketData"),
        new(LogEvents.PacketDataSkipped, "PDT", LogLevel.Warn, "坏包跳过 {Count} 项：{Reason}", true, "Services.PacketData"),
        new(LogEvents.PacketDataWriteFailed, "PDT", LogLevel.Error, "保存写入失败：{Reason}", false, "Services.PacketData"),
        new(LogEvents.FilterCompileFailed, "FLT", LogLevel.Info, "过滤器编译失败：{Reason}", false, "Modules.Filtering"),
        new(LogEvents.SearchIndexDegraded, "FLT", LogLevel.Warn, "搜索索引不可用，已降级全量扫描：{Reason}", true, "Services.Search"),
        new(LogEvents.SearchCancelled, "FLT", LogLevel.Info, "搜索已取消：会话 {SessionId}，已扫描 {Scanned} 包", false, "Services.Search"),
        new(LogEvents.AttributionDegraded, "ATR", LogLevel.Warn, "归属兜底降级：{Reason}", false, "Modules.Capture"),
        new(LogEvents.TSharkProcessFailed, "TSH", LogLevel.Warn, "tshark 启动/运行失败：{Reason}", true, "Modules.TShark"),
        new(LogEvents.TSharkEkParseFailed, "TSH", LogLevel.Warn, "tshark EK JSON 解析失败：{Reason}", true, "Modules.TShark"),
        new(LogEvents.UseCaseCompleted, "APP", LogLevel.Info, "用例完成：{UseCase} 耗时 {ElapsedMs}ms", false, "Application"),
        new(LogEvents.UseCaseValidationFailed, "APP", LogLevel.Info, "用例校验失败：{UseCase} {Reason}", false, "Application"),
        new(LogEvents.UseCaseFailed, "APP", LogLevel.Error, "用例未预期异常：{UseCase}", false, "Application"),
        new(LogEvents.SchedulerComponentFailed, "SCH", LogLevel.Warn, "组件连续失败：{Component}", false, "Kernel"),
        new(LogEvents.WorkspacePanelSwitched, "WKS", LogLevel.Debug, "工作台面板切换：{PanelId} 耗时 {ElapsedMs}ms", true, "Kernel.Workspaces"),
        new(LogEvents.WorkspaceLayoutFallback, "WKS", LogLevel.Warn, "布局恢复/保存失败，回退默认布局：{Reason}", false, "Kernel.Workspaces"),
        new(LogEvents.WorkspacePanelUnavailable, "WKS", LogLevel.Warn, "面板不可用：{PanelId} 原因 {Reason}", false, "Kernel.Workspaces"),
        new(LogEvents.LibraryTaskCompleted, "LIB", LogLevel.Info, "资料库任务完成：{Action} {Detail}", false, "UI.Library"),
        new(LogEvents.LibraryTaskFailed, "LIB", LogLevel.Warn, "资料库任务失败：{Action} {Reason}", false, "UI.Library"),
        new(LogEvents.UiAppearanceApplied, "UI", LogLevel.Debug, "外观/本地化应用：{Mode}", true, "UI.Services"),
        new(LogEvents.UiServiceResolved, "UI", LogLevel.Debug, "界面服务解析：{Service}", true, "UI.Services"),
        new(LogEvents.UiInteractionDegraded, "UI", LogLevel.Warn, "界面交互降级：{Reason}", false, "UI.Services"),
        new(LogEvents.UiUnhandledException, "UI", LogLevel.Error, "未处理异常：{Reason}", false, "UI.Services"),
        new(LogEvents.UiClipboardOrPickerFailed, "UI", LogLevel.Warn, "剪贴板/文件选择失败：{Reason}", false, "UI.Services"),
        new(LogEvents.ProxyListenStateChanged, "PRX", LogLevel.Info, "代理监听{Action}：{Endpoint}", false, "Modules.Proxy"),
        new(LogEvents.ProxyTlsHandshakeFailed, "PRX", LogLevel.Warn, "TLS 握手失败：{Host} {Reason}", false, "Modules.Proxy"),
        new(LogEvents.ProxyUpstreamConnectFailed, "PRX", LogLevel.Warn, "上游连接失败：{Target} {Reason}", true, "Modules.Proxy"),
        new(LogEvents.ProxyProtocolError, "PRX", LogLevel.Debug, "代理协议错误：{Reason}", true, "Modules.Proxy"),
        new(LogEvents.ProxyConnectionAborted, "PRX", LogLevel.Warn, "代理连接异常断开：{Reason}", false, "Modules.Proxy"),
        new(LogEvents.RuleHit, "RUL", LogLevel.Debug, "规则命中：{RuleId} {RuleName}", true, "Modules.Rules"),
        new(LogEvents.RuleActionFailed, "RUL", LogLevel.Error, "重写动作异常：{RuleId} {Reason}", true, "Modules.Rules"),
        new(LogEvents.RuleScriptFailed, "RUL", LogLevel.Warn, "脚本执行失败：{RuleId} {Reason}", true, "Modules.Rules"),
        new(LogEvents.RuleBreakpointTimeout, "RUL", LogLevel.Warn, "断点等待超时自动放行：{PauseId}", false, "Modules.Rules"),
        new(LogEvents.RuleModificationInvalid, "RUL", LogLevel.Error, "改包校验失败：{RuleId} {Reason}", false, "Modules.Rules"),
        new(LogEvents.RuleInterceptBackendFailed, "RUL", LogLevel.Error, "拦截后端异常：{Reason}", false, "Modules.Rules"),
        new(LogEvents.RuleWebHookFallback, "RUL", LogLevel.Warn, "WebHook 回退：{Reason}", true, "Modules.Rules"),
        new(LogEvents.RuleSequenceOverflow, "RUL", LogLevel.Error, "序号补偿表溢出：{RuleId}", false, "Modules.Rules"),
    ];

    /// <summary>全部已登记事件码。</summary>
    public static IReadOnlyList<LogEventDescriptor> All => Registered;

    /// <summary>按事件码查询。</summary>
    public static bool TryGet(string id, out LogEventDescriptor? descriptor)
    {
        foreach (var item in Registered)
        {
            if (string.Equals(item.Id, id, StringComparison.Ordinal))
            {
                descriptor = item;
                return true;
            }
        }

        descriptor = null;
        return false;
    }

    /// <summary>按前缀查询。</summary>
    public static IReadOnlyList<LogEventDescriptor> ByPrefix(string prefix)
    {
        var result = new List<LogEventDescriptor>();
        foreach (var item in Registered)
        {
            if (string.Equals(item.Prefix, prefix, StringComparison.Ordinal))
            {
                result.Add(item);
            }
        }

        return result;
    }

    /// <summary>校验事件码唯一性与格式（<c>PREFIX-1001</c>，类别位 1–4 或 5）。返回错误列表，空表示通过。</summary>
    public static IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Registered)
        {
            if (!seen.Add(item.Id))
            {
                errors.Add($"重复事件码：{item.Id}");
            }

            var parts = item.Id.Split('-');
            if (parts.Length != 2 || parts[0].Length is < 2 or > 3 || parts[1].Length != 4 ||
                !int.TryParse(parts[1], out var number) || number < 1001 || number > 4999 ||
                parts[0] != item.Prefix)
            {
                errors.Add($"事件码格式非法：{item.Id}");
            }
        }

        return errors;
    }
}

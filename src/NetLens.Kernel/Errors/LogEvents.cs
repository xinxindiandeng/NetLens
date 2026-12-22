namespace NetLens.Kernel.Errors;

/// <summary>已登记事件码常量（与《事件码总表》一一对应；不得使用表外前缀）。</summary>
public static class LogEvents
{
    /// <summary>CAP-1001：抓包源打开成功。</summary>
    public const string CaptureSourceOpened = "CAP-1001";

    /// <summary>CAP-1002：抓包源打开失败。</summary>
    public const string CaptureSourceOpenFailed = "CAP-1002";

    /// <summary>CAP-2001：背压丢弃（采样/聚合）。</summary>
    public const string CaptureBackpressureDrop = "CAP-2001";

    /// <summary>CAP-3001：抓包源异常退出（重启）。</summary>
    public const string CaptureSourceRestarted = "CAP-3001";

    /// <summary>CAP-3002：达最大重启次数，会话降级。</summary>
    public const string CaptureSourceDegraded = "CAP-3002";

    /// <summary>DIS-1001：逐层解析（Debug，默认采样）。</summary>
    public const string DissectionLayer = "DIS-1001";

    /// <summary>DIS-2001：解析器异常（聚合 Warn + Expert）。</summary>
    public const string DissectorException = "DIS-2001";

    /// <summary>DIS-2002：解析器熔断。</summary>
    public const string DissectorCircuitOpen = "DIS-2002";

    /// <summary>DIS-2003：深度/节点超限。</summary>
    public const string DissectionLimitExceeded = "DIS-2003";

    /// <summary>FLW-2001：流表超限淘汰。</summary>
    public const string FlowTableEvicted = "FLW-2001";

    /// <summary>FLW-2002：重组缺口。</summary>
    public const string FlowReassemblyGap = "FLW-2002";

    /// <summary>FLW-2003：缓冲超限截断。</summary>
    public const string FlowBufferTruncated = "FLW-2003";

    /// <summary>FLW-2004：会话拼装异常。</summary>
    public const string FlowAssemblyError = "FLW-2004";

    /// <summary>CLS-2001：分类器异常（聚合 Warn）。</summary>
    public const string ClassifierException = "CLS-2001";

    /// <summary>CLS-2002：分类规则/着色规则加载失败（保留上一份好快照）。</summary>
    public const string ClassificationRuleLoadFailed = "CLS-2002";

    /// <summary>STO-1001：会话创建/关闭。</summary>
    public const string SessionLifecycle = "STO-1001";

    /// <summary>STO-2001：批量写入失败。</summary>
    public const string StorageWriteFailed = "STO-2001";

    /// <summary>STO-2002：磁盘空间不足。</summary>
    public const string StorageDiskFull = "STO-2002";

    /// <summary>STO-2003：崩溃恢复结果。</summary>
    public const string StorageRecovered = "STO-2003";

    /// <summary>STO-2004：单会话达体积上限。</summary>
    public const string StorageSessionLimit = "STO-2004";

    /// <summary>STO-2005：备注/插件 KV/实时表写入失败。</summary>
    public const string StorageAuxWriteFailed = "STO-2005";

    /// <summary>BIN-1004：选区备注添加（Info；只记 packetId/source/offset/length，不记备注文本）。</summary>
    public const string PacketNoteAdded = "BIN-1004";

    /// <summary>BIN-1005：选区备注删除（Info；只记 noteId 与 packetId/source）。</summary>
    public const string PacketNoteRemoved = "BIN-1005";

    /// <summary>PDT-1001：保存包数据完成。</summary>
    public const string PacketDataSaved = "PDT-1001";

    /// <summary>PDT-1002：读取包数据完成/会话创建。</summary>
    public const string PacketDataRead = "PDT-1002";

    /// <summary>PDT-2002：坏包跳过/项预算超限。</summary>
    public const string PacketDataSkipped = "PDT-2002";

    /// <summary>PDT-2003：保存写入失败/磁盘不足/取消。</summary>
    public const string PacketDataWriteFailed = "PDT-2003";

    /// <summary>FLT-1001：显示过滤器编译失败（结构化 FilterError，Info）。</summary>
    public const string FilterCompileFailed = "FLT-1001";

    /// <summary>FLT-2001：FTS 索引不可用/写入失败（Warn，降级内存扫描）。</summary>
    public const string SearchIndexDegraded = "FLT-2001";

    /// <summary>FLT-2002：搜索取消（Info）。</summary>
    public const string SearchCancelled = "FLT-2002";

    /// <summary>ATR-2001：归属降级（ETW/连接表/抓包组件不可用，回退其他来源或未归属）。</summary>
    public const string AttributionDegraded = "ATR-2001";

    /// <summary>TSH-2001：tshark 启动失败/异常退出（Error/Warn；熔断后回退内置解析）。</summary>
    public const string TSharkProcessFailed = "TSH-2001";

    /// <summary>TSH-2002：tshark EK JSON 解析失败（采样 Warn 聚合）。</summary>
    public const string TSharkEkParseFailed = "TSH-2002";

    /// <summary>APP-1001：用例完成。</summary>
    public const string UseCaseCompleted = "APP-1001";

    /// <summary>APP-2001：用例校验失败。</summary>
    public const string UseCaseValidationFailed = "APP-2001";

    /// <summary>APP-3001：用例未预期异常。</summary>
    public const string UseCaseFailed = "APP-3001";

    /// <summary>SCH-2002：模块/订阅者连续失败。</summary>
    public const string SchedulerComponentFailed = "SCH-2002";

    /// <summary>WKS-1001：工作台面板切换 / 布局持久化采样（Debug，默认采样）。</summary>
    public const string WorkspacePanelSwitched = "WKS-1001";

    /// <summary>WKS-2001：布局文件损坏 / Schema 不兼容或保存失败，回退默认布局（Warn）。</summary>
    public const string WorkspaceLayoutFallback = "WKS-2001";

    /// <summary>WKS-2002：面板不可用（模块未安装 / 能力不可用 / 无选中）。</summary>
    public const string WorkspacePanelUnavailable = "WKS-2002";

    /// <summary>LIB-1001：资料库长任务（导入/导出/读取）完成。</summary>
    public const string LibraryTaskCompleted = "LIB-1001";

    /// <summary>LIB-2001：资料库长任务失败。</summary>
    public const string LibraryTaskFailed = "LIB-2001";

    /// <summary>UI-1001：外观 / 本地化应用采样（Debug，默认采样）。</summary>
    public const string UiAppearanceApplied = "UI-1001";

    /// <summary>UI-1002：ViewModel 与界面服务解析采样（Debug，默认采样）。</summary>
    public const string UiServiceResolved = "UI-1002";

    /// <summary>UI-2001：导航 / 弹窗 / 快捷键冲突 / 图标缺失等界面交互降级。</summary>
    public const string UiInteractionDegraded = "UI-2001";

    /// <summary>UI-3001：未处理异常（Error；先落盘再呈现）。</summary>
    public const string UiUnhandledException = "UI-3001";

    /// <summary>UI-3002：剪贴板 / 文件选择失败。</summary>
    public const string UiClipboardOrPickerFailed = "UI-3002";

    /// <summary>PRX-1001：代理监听启动/停止（Info）。</summary>
    public const string ProxyListenStateChanged = "PRX-1001";

    /// <summary>PRX-2001：TLS 握手 / 证书宿主不匹配（Warn；含脱敏 host）。</summary>
    public const string ProxyTlsHandshakeFailed = "PRX-2001";

    /// <summary>PRX-2002：上游连接失败（Warn）。</summary>
    public const string ProxyUpstreamConnectFailed = "PRX-2002";

    /// <summary>PRX-2003：代理协议错误（Debug）。</summary>
    public const string ProxyProtocolError = "PRX-2003";

    /// <summary>PRX-4001：代理连接异常断开（Warn）。</summary>
    public const string ProxyConnectionAborted = "PRX-4001";

    /// <summary>RUL-1001：规则命中（Debug）。</summary>
    public const string RuleHit = "RUL-1001";

    /// <summary>RUL-2001：重写动作异常（Error，聚合）。</summary>
    public const string RuleActionFailed = "RUL-2001";

    /// <summary>RUL-2002：脚本编译 / 执行失败或超时（Warn）。</summary>
    public const string RuleScriptFailed = "RUL-2002";

    /// <summary>RUL-2003：断点等待超时自动放行（Warn）。</summary>
    public const string RuleBreakpointTimeout = "RUL-2003";

    /// <summary>RUL-2004：改包校验失败（Error）。</summary>
    public const string RuleModificationInvalid = "RUL-2004";

    /// <summary>RUL-2005：拦截后端异常（Error → 停止拦截会话）。</summary>
    public const string RuleInterceptBackendFailed = "RUL-2005";

    /// <summary>RUL-2006：WebHook 超时用回退策略（Warn）。</summary>
    public const string RuleWebHookFallback = "RUL-2006";

    /// <summary>RUL-2007：序号补偿表溢出（Error；拒绝该变长改包）。</summary>
    public const string RuleSequenceOverflow = "RUL-2007";
}

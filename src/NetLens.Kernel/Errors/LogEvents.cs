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

    /// <summary>BIN-1006：包书签切换（Info；只记 packetId 与切换后状态）。</summary>
    public const string PacketBookmarkToggled = "BIN-1006";

    /// <summary>BIN-1007：TLS 证书链解析 / PEM 导出（Info；只记包 ID、证书数与导出结果）。</summary>
    public const string TlsCertificateChain = "BIN-1007";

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

    /// <summary>ATR-1001：应用定向抓包范围建立/解析完成（目标与排除项数量、是否含子进程）。</summary>
    public const string AttributionScopeEstablished = "ATR-1001";

    /// <summary>ATR-2001：归属降级（ETW/连接表/抓包组件不可用，回退其他来源或未归属）。</summary>
    public const string AttributionDegraded = "ATR-2001";

    /// <summary>ATR-2004：多源归并迟到率超阈值（迟到包已追加并标 IsLateArrival，不回头插队）。</summary>
    public const string AttributionLateArrival = "ATR-2004";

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

    /// <summary>PRX-2004：转发侧规则改写跳过（Debug；跨主机或改正文等不支持场景）。</summary>
    public const string ProxyRuleRewriteSkipped = "PRX-2004";

    /// <summary>PRX-2005：请求被规则直接回包（Info；命中 <c>mock-response</c>，未转发上游）。</summary>
    public const string ProxyRuleMockServed = "PRX-2005";

    /// <summary>PRX-2006：连接目标改写生效（Info；命中 <c>redirect</c>，上游连接改到新 host:port，请求字节与 Host 头不变）。</summary>
    public const string ProxyRuleRedirectApplied = "PRX-2006";

    /// <summary>PRX-2007：断点暂停 / 决议（Info；命中 <c>breakpoint</c> 时暂停，放行、中止或超时后结束）。</summary>
    public const string ProxyBreakpointPaused = "PRX-2007";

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

    /// <summary>SCH-1001：模块租约获取/加载审计（Info）。</summary>
    public const string SchedulerModuleLease = "SCH-1001";

    /// <summary>SCH-1002：延迟资源加载审计（Debug/Info）。</summary>
    public const string SchedulerLazyResourceAudit = "SCH-1002";

    /// <summary>SCH-1003：预热计划/预热结果（Info）。</summary>
    public const string SchedulerWarmupPlanned = "SCH-1003";

    /// <summary>SCH-2001：任务队列满/排队或执行超时（Warn）。</summary>
    public const string SchedulerQueueFull = "SCH-2001";

    /// <summary>SCH-2003：通道饱和（并发与队列同时打满，Warn）。</summary>
    public const string SchedulerLaneSaturated = "SCH-2003";

    /// <summary>SCH-3001：调度内部异常（Error）。</summary>
    public const string SchedulerInternalError = "SCH-3001";

    /// <summary>MEM-1001：内存压力级别变化（Info）。</summary>
    public const string MemoryPressureChanged = "MEM-1001";

    /// <summary>MEM-1002：内存回缩触发/完成（Info）。</summary>
    public const string MemoryTrimRequested = "MEM-1002";

    /// <summary>MEM-1003：内存/池快照采样（Debug）。</summary>
    public const string MemoryPoolSnapshot = "MEM-1003";

    /// <summary>MEM-2001：内存租约被拒绝或回缩失败（Warn）。</summary>
    public const string MemoryLeaseRejected = "MEM-2001";

    /// <summary>MEM-2002：临界/紧急压力下的降级动作（Warn）。</summary>
    public const string MemoryCriticalDegraded = "MEM-2002";

    /// <summary>MEM-2003：疑似池泄漏/长时间打满（Warn）。</summary>
    public const string MemoryPoolLeakSuspected = "MEM-2003";

    /// <summary>MEM-3001：内存记账内部异常（Error）。</summary>
    public const string MemoryAccountingError = "MEM-3001";

    /// <summary>MEM-3002：池契约违规（双归还等，Error）。</summary>
    public const string MemoryPoolContractViolation = "MEM-3002";

    /// <summary>PRC-1001：受管子进程启动/退出（Info）。</summary>
    public const string ProcessLifecycle = "PRC-1001";

    /// <summary>PRC-2001：子进程异常退出/重启失败（Warn）。</summary>
    public const string ProcessRestartFailed = "PRC-2001";

    /// <summary>PRC-2002：进程槽位满或熔断（Warn）。</summary>
    public const string ProcessSlotFull = "PRC-2002";

    /// <summary>PRC-3001：子进程清理失败（Error）。</summary>
    public const string ProcessCleanupFailed = "PRC-3001";

    /// <summary>RTC-1001：WebRTC 会话更新（Debug）。</summary>
    public const string RealtimeSessionUpdated = "RTC-1001";

    /// <summary>RTC-1002：SRTP 密钥加载/清空完成（Info；仅计数，不含密钥）。</summary>
    public const string RealtimeKeysLoaded = "RTC-1002";

    /// <summary>RTC-2001：流未解密（无密钥，Warn 聚合）。</summary>
    public const string RealtimeStreamUndecrypted = "RTC-2001";

    /// <summary>RTC-2002：SRTP 认证失败（Warn）。</summary>
    public const string RealtimeAuthFailed = "RTC-2002";

    /// <summary>RTC-2003：重放保护拒绝（Warn）。</summary>
    public const string RealtimeReplayError = "RTC-2003";

    /// <summary>RTC-2004：会话关联歧义（Warn）。</summary>
    public const string RealtimeCorrelationAmbiguous = "RTC-2004";

    /// <summary>RTC-3001：密钥文件/材料加载失败（Error；不含密钥内容）。</summary>
    public const string RealtimeKeyLoadFailed = "RTC-3001";

    /// <summary>UPD-1001：更新检查/离线包校验完成（Info）。</summary>
    public const string UpdateCheckCompleted = "UPD-1001";

    /// <summary>UPD-1002：下载/校验/暂存完成（Info）。</summary>
    public const string UpdateDownloadCompleted = "UPD-1002";

    /// <summary>UPD-1003：更新计划生成/干跑应用（Info）。</summary>
    public const string UpdatePlanCreated = "UPD-1003";

    /// <summary>UPD-1004：更新应用/热插拔提交完成（Info）。</summary>
    public const string UpdateApplied = "UPD-1004";

    /// <summary>UPD-1005：回滚完成（Info）。</summary>
    public const string UpdateRollbackCompleted = "UPD-1005";

    /// <summary>UPD-2001：限流/离线回退（Warn）。</summary>
    public const string UpdateRateLimited = "UPD-2001";

    /// <summary>UPD-2002：环境阻塞/延迟（Warn）。</summary>
    public const string UpdateEnvironmentBlocked = "UPD-2002";

    /// <summary>UPD-2003：热插拔排空/等待超时（Warn）。</summary>
    public const string UpdateDrainTimedOut = "UPD-2003";

    /// <summary>UPD-2004：跳过/固定/渠道拒绝（Info/Warn）。</summary>
    public const string UpdateVersionRejected = "UPD-2004";

    /// <summary>UPD-3001：验签/哈希/清单/暂存失败（Error）。</summary>
    public const string UpdateVerifyFailed = "UPD-3001";

    /// <summary>UPD-3002：更新应用失败（已回滚，Error）。</summary>
    public const string UpdateApplyFailed = "UPD-3002";

    /// <summary>UPD-3003：热插拔失败（已回滚或状态保存失败，Error）。</summary>
    public const string UpdateHotSwapFailed = "UPD-3003";

    /// <summary>UPD-3004：回滚失败（Error）。</summary>
    public const string UpdateRollbackFailed = "UPD-3004";

    /// <summary>UPD-3005：版本/插件 API/降级不兼容（Error）。</summary>
    public const string UpdateIncompatible = "UPD-3005";

    /// <summary>MOD-1001：改包计划生成（Info）。</summary>
    public const string ModificationPlanCreated = "MOD-1001";

    /// <summary>MOD-1002：改包预览/校验完成（Info）。</summary>
    public const string ModificationPreviewCompleted = "MOD-1002";

    /// <summary>MOD-1003：改包执行提交成功（Info）。</summary>
    public const string ModificationExecuted = "MOD-1003";

    /// <summary>MOD-1004：改包中止（Info）。</summary>
    public const string ModificationAborted = "MOD-1004";

    /// <summary>MOD-2001：改包校验失败/计划阻塞（Warn）。</summary>
    public const string ModificationValidationFailed = "MOD-2001";

    /// <summary>MOD-2002：协议修复失败（Error）。</summary>
    public const string ModificationRepairFailed = "MOD-2002";

    /// <summary>MOD-2003：改包提交/发送失败（Error）。</summary>
    public const string ModificationExecutionFailed = "MOD-2003";

    /// <summary>LIN-1001：回抓期望登记（Info）。</summary>
    public const string LineageWatchArmed = "LIN-1001";

    /// <summary>LIN-1002：回抓命中并关联轨迹（Info）。</summary>
    public const string RecaptureMatched = "LIN-1002";

    /// <summary>LIN-2001：回抓歧义/活跃期望超限（Warn）。</summary>
    public const string RecaptureAmbiguous = "LIN-2001";

    /// <summary>LIN-2002：回抓期望过期未命中（Warn）。</summary>
    public const string RecaptureExpired = "LIN-2002";

    /// <summary>LIN-2003：轨迹/改包记录持久化失败（Warn）。</summary>
    public const string LineagePersistFailed = "LIN-2003";

    /// <summary>LIN-2004：回抓匹配超时/异常跳过（Debug，聚合采样）。</summary>
    public const string RecaptureMatchSkipped = "LIN-2004";

    /// <summary>LIN-2005：回抓验证结论完成（Info）。</summary>
    public const string RecaptureVerified = "LIN-2005";

    /// <summary>AI-2001：AI Provider 超时 / 鉴权失败 / 未配置，降级为离线回退（Warn）。</summary>
    public const string AiProviderDegraded = "AI-2001";

    /// <summary>HOK-1001：WebHook 服务启动 / 停止（Info）。</summary>
    public const string WebHookStateChanged = "HOK-1001";

    /// <summary>HOK-1002：WebHook 外部决策命中——放行（内置规则让位）或拒绝阻断（Info）。</summary>
    public const string WebHookDecisionApplied = "HOK-1002";

    /// <summary>HOK-2001：WebHook 目标 5xx / 超时 / 网络错误，按策略放行（Warn）。</summary>
    public const string WebHookTargetFailed = "HOK-2001";

    /// <summary>HOK-2002：WebHook 超出每秒配额或并发上限，丢弃回调（Warn）。</summary>
    public const string WebHookBudgetExceeded = "HOK-2002";

    /// <summary>HOK-2003：WebHook 返回协议非法或回调载荷无法解析（Warn）。</summary>
    public const string WebHookProtocolInvalid = "HOK-2003";

    /// <summary>HOK-2004：WebHook 规则匹配条件无法解析，跳过该规则（fail-open，Warn）。</summary>
    public const string WebHookRuleInvalid = "HOK-2004";

    /// <summary>FWD-1001：转发器启动 / 停止（Info）。</summary>
    public const string ForwarderStateChanged = "FWD-1001";

    /// <summary>FWD-2001：转发目标错误 / 5xx / 超时（Warn）。</summary>
    public const string ForwarderTargetFailed = "FWD-2001";

    /// <summary>FWD-2002：转发队列已满，丢弃新项并计数（Warn）。</summary>
    public const string ForwarderQueueDropped = "FWD-2002";

    /// <summary>FWD-2003：转发目标连续失败熔断 30 秒（Warn）。</summary>
    public const string ForwarderCircuitOpen = "FWD-2003";

    /// <summary>PLG-1001：插件加载 / 卸载（Info；仅记 id 与动作）。</summary>
    public const string PluginLoadUnload = "PLG-1001";

    /// <summary>PLG-1002：插件权限授予 / 撤销审计（Info；仅记 id 与权限位，不含内容）。</summary>
    public const string PluginPermissionAudit = "PLG-1002";

    /// <summary>PLG-1003：插件扩展点注册 / 卸载回滚（Warn；单项回滚失败仅记日志不阻塞）。</summary>
    public const string PluginRegistrationRollback = "PLG-1003";

    /// <summary>PLG-2001：插件清单校验 / 加载失败（Warn）。</summary>
    public const string PluginLoadFailed = "PLG-2001";

    /// <summary>PLG-2002：插件连续失败达阈值已自动禁用（Warn）。</summary>
    public const string PluginAutoDisabled = "PLG-2002";

    /// <summary>PLG-2003：插件分析器异常已隔离（Warn）。</summary>
    public const string PluginAnalyzerIsolated = "PLG-2003";

    /// <summary>PLG-3001：进程外插件宿主崩溃（Error）。</summary>
    public const string PluginHostCrashed = "PLG-3001";

    /// <summary>KNW-1001：知识查询完成（Info；仅记模式与耗时）。</summary>
    public const string KnowledgeQueryCompleted = "KNW-1001";

    /// <summary>KNW-1002：包特性匹配（Info；仅记包 ID 与命中数）。</summary>
    public const string KnowledgeTraitsMatched = "KNW-1002";

    /// <summary>KNW-1003：知识库 / 知识包加载（Info）。</summary>
    public const string KnowledgeBaseLoaded = "KNW-1003";

    /// <summary>KNW-2001：知识包提供者异常（已隔离，继续其他来源）。</summary>
    public const string KnowledgeProviderFailed = "KNW-2001";

    /// <summary>KNW-2002：特性 / 检索规则解析失败已跳过。</summary>
    public const string KnowledgeRuleFailed = "KNW-2002";

    /// <summary>KNW-2003：引用校验剔除无效引用。</summary>
    public const string KnowledgeCitationRemoved = "KNW-2003";

    /// <summary>KNW-2004：LLM 润色失败 / 超时 / 校验不通过，已回退离线答案。</summary>
    public const string KnowledgeLlmFallback = "KNW-2004";

    /// <summary>KNW-2005：知识缺口已记录。</summary>
    public const string KnowledgeGapRecorded = "KNW-2005";

    /// <summary>KNW-3001：知识内容包校验 / 签名失败（Error）。</summary>
    public const string KnowledgePackInvalid = "KNW-3001";

    /// <summary>TUN-1001：隧道设备连接 / 断开（Info）。</summary>
    public const string TunnelDeviceConnected = "TUN-1001";

    /// <summary>TUN-2001：隧道心跳超时 / 设备掉线（Warn）。</summary>
    public const string TunnelHeartbeatMissed = "TUN-2001";

    /// <summary>TUN-2002：隧道帧格式 / 校验错误（Warn）。</summary>
    public const string TunnelFrameInvalid = "TUN-2002";

    /// <summary>TUN-2003：隧道转换器异常（Warn）。</summary>
    public const string TunnelConverterFailed = "TUN-2003";

    /// <summary>TUN-3001：TUN 设备创建失败（Error，不静默降级）。</summary>
    public const string TunnelDeviceCreateFailed = "TUN-3001";

    /// <summary>BRG-1001：设备配对创建 / 兑换（Info，不记录令牌）。</summary>
    public const string DevicePairingActivity = "BRG-1001";

    /// <summary>BRG-2001：ADB 命令失败（Warn，含脱敏后的 stderr 摘要）。</summary>
    public const string AdbCommandFailed = "BRG-2001";

    /// <summary>BRG-2002：证书门户启动失败（Warn）。</summary>
    public const string CertificatePortalFailed = "BRG-2002";

    /// <summary>RMT-1001：远程 Agent 连接 / 认证 / 源创建（Info）。</summary>
    public const string RemoteAgentActivity = "RMT-1001";

    /// <summary>RMT-2001：远程 Agent 断开（Warn），指数退避重连。</summary>
    public const string RemoteAgentDisconnected = "RMT-2001";

    /// <summary>RMT-2002：SSH / rpcap 认证失败（Error，凭据脱敏）。</summary>
    public const string RemoteAuthFailed = "RMT-2002";

    /// <summary>ANL-1001：包分析开始（Info）。</summary>
    public const string AnalysisStarted = "ANL-1001";

    /// <summary>ANL-1002：包分析完成（Info，含耗时与分析器数）。</summary>
    public const string AnalysisCompleted = "ANL-1002";

    /// <summary>ANL-2001：单个分析器异常 / 超时，已跳过（Warn，聚合）。</summary>
    public const string AnalyzerFailed = "ANL-2001";

    /// <summary>ANL-2002：LLM 失败 / 超时 / 断路器打开，回退离线（Warn）。</summary>
    public const string AnalysisLlmFailed = "ANL-2002";

    /// <summary>ANL-2003：证据校验剔除洞察（Warn，仅计数与 Code）。</summary>
    public const string InsightDropped = "ANL-2003";

    /// <summary>ANL-2004：分析输入超预算已裁剪（Warn）。</summary>
    public const string AnalysisInputTrimmed = "ANL-2004";

    /// <summary>ANL-2005：分析范围为空（Info）。</summary>
    public const string AnalysisScopeEmpty = "ANL-2005";

    /// <summary>CTX-1001：上下文菜单打开成功采样（Debug）。</summary>
    public const string ContextMenuOpened = "CTX-1001";

    /// <summary>CTX-1002：上下文菜单命令执行完成（Info，不含内容）。</summary>
    public const string ContextMenuCommandExecuted = "CTX-1002";

    /// <summary>CTX-1003：上下文菜单构建超预算（Debug 采样）。</summary>
    public const string ContextMenuOverBudget = "CTX-1003";

    /// <summary>CTX-2001：插件 provider 异常 / 超时 / 与核心 CommandId 冲突（Warn 聚合）。</summary>
    public const string ContextMenuProviderFailed = "CTX-2001";

    /// <summary>CTX-2002：插件命令执行失败 / 超时（Warn）。</summary>
    public const string ContextMenuPluginCommandFailed = "CTX-2002";

    /// <summary>CTX-3001：未知命令 / 无权限 / 目标失效（Warn）。</summary>
    public const string ContextMenuInvalidCommand = "CTX-3001";

    /// <summary>DIA-2002：日志落点/队列丢弃（Warn，按窗口自记一条，F90 LogPipeline/FileLogSink）。</summary>
    public const string LogFanoutDropped = "DIA-2002";
}

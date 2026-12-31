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
        new(LogEvents.AttributionScopeEstablished, "ATR", LogLevel.Info, "应用范围建立：目标 {Targets} 排除 {Excludes} 含子进程 {Children}", false, "Services.Applications"),
        new(LogEvents.AttributionDegraded, "ATR", LogLevel.Warn, "归属兜底降级：{Reason}", false, "Modules.Capture"),
        new(LogEvents.AttributionLateArrival, "ATR", LogLevel.Warn, "多源归并迟到率超阈值：{Late}/{Emitted}", true, "Modules.Capture"),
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
        new(LogEvents.PacketBookmarkToggled, "BIN", LogLevel.Info, "包书签切换：{PacketId} {Bookmarked}", false, "Services.Bookmarks"),
        new(LogEvents.TlsCertificateChain, "BIN", LogLevel.Info, "TLS 证书链解析/导出：{PacketId} {Detail}", false, "Services.Tls"),
        new(LogEvents.ProxyListenStateChanged, "PRX", LogLevel.Info, "代理监听{Action}：{Endpoint}", false, "Modules.Proxy"),
        new(LogEvents.ProxyTlsHandshakeFailed, "PRX", LogLevel.Warn, "TLS 握手失败：{Host} {Reason}", false, "Modules.Proxy"),
        new(LogEvents.ProxyUpstreamConnectFailed, "PRX", LogLevel.Warn, "上游连接失败：{Target} {Reason}", true, "Modules.Proxy"),
        new(LogEvents.ProxyProtocolError, "PRX", LogLevel.Debug, "代理协议错误：{Reason}", true, "Modules.Proxy"),
        new(LogEvents.ProxyConnectionAborted, "PRX", LogLevel.Warn, "代理连接异常断开：{Reason}", false, "Modules.Proxy"),
        new(LogEvents.ProxyRuleRedirectApplied, "PRX", LogLevel.Info, "连接目标改写：{From} → {To}", true, "Modules.Proxy"),
        new(LogEvents.ProxyBreakpointPaused, "PRX", LogLevel.Info, "断点暂停/决议：{Summary}", true, "Modules.Proxy"),
        new(LogEvents.RuleHit, "RUL", LogLevel.Debug, "规则命中：{RuleId} {RuleName}", true, "Modules.Rules"),
        new(LogEvents.RuleActionFailed, "RUL", LogLevel.Error, "重写动作异常：{RuleId} {Reason}", true, "Modules.Rules"),
        new(LogEvents.RuleScriptFailed, "RUL", LogLevel.Warn, "脚本执行失败：{RuleId} {Reason}", true, "Modules.Rules"),
        new(LogEvents.RuleBreakpointTimeout, "RUL", LogLevel.Warn, "断点等待超时自动放行：{PauseId}", false, "Modules.Rules"),
        new(LogEvents.RuleModificationInvalid, "RUL", LogLevel.Error, "改包校验失败：{RuleId} {Reason}", false, "Modules.Rules"),
        new(LogEvents.RuleInterceptBackendFailed, "RUL", LogLevel.Error, "拦截后端异常：{Reason}", false, "Modules.Rules"),
        new(LogEvents.RuleWebHookFallback, "RUL", LogLevel.Warn, "WebHook 回退：{Reason}", true, "Modules.Rules"),
        new(LogEvents.RuleSequenceOverflow, "RUL", LogLevel.Error, "序号补偿表溢出：{RuleId}", false, "Modules.Rules"),
        new(LogEvents.SchedulerModuleLease, "SCH", LogLevel.Info, "模块租约获取：{ModuleId} {Reason}", false, "Services.RuntimeScheduler"),
        new(LogEvents.SchedulerLazyResourceAudit, "SCH", LogLevel.Debug, "延迟资源加载审计：{ResourceId} {Reason}", true, "Services.RuntimeScheduler"),
        new(LogEvents.SchedulerWarmupPlanned, "SCH", LogLevel.Info, "预热计划结果：{Count} 项，耗时 {ElapsedMs}ms", false, "Services.RuntimeScheduler"),
        new(LogEvents.SchedulerQueueFull, "SCH", LogLevel.Warn, "调度队列满/超时：{Lane} {Reason}", true, "Kernel.Scheduling"),
        new(LogEvents.SchedulerLaneSaturated, "SCH", LogLevel.Warn, "调度通道饱和：{Lane}", true, "Kernel.Scheduling"),
        new(LogEvents.SchedulerInternalError, "SCH", LogLevel.Error, "调度内部异常：{Reason}", false, "Kernel.Scheduling"),
        new(LogEvents.MemoryPressureChanged, "MEM", LogLevel.Info, "内存压力级别变化：{Level}（已用 {Used}/{Limit} 字节）", false, "Kernel.Scheduling"),
        new(LogEvents.MemoryTrimRequested, "MEM", LogLevel.Info, "内存回缩：等级 {Level}，用途 {Kind}，目标 {TargetBytes} 字节", false, "Kernel.Scheduling"),
        new(LogEvents.MemoryPoolSnapshot, "MEM", LogLevel.Debug, "内存/池快照：{Used}/{Limit} 字节，租约 {Leases}", true, "Kernel.Scheduling"),
        new(LogEvents.MemoryLeaseRejected, "MEM", LogLevel.Warn, "内存租约被拒绝：{Kind} {Account} 申请 {Bytes} 字节", true, "Kernel.Scheduling"),
        new(LogEvents.MemoryCriticalDegraded, "MEM", LogLevel.Warn, "内存临界降级：{Level} {Reason}", false, "Kernel.Scheduling"),
        new(LogEvents.MemoryPoolLeakSuspected, "MEM", LogLevel.Warn, "疑似内存池异常：{Reason}", true, "Kernel.Scheduling"),
        new(LogEvents.MemoryAccountingError, "MEM", LogLevel.Error, "内存记账异常：{Reason}", false, "Kernel.Scheduling"),
        new(LogEvents.MemoryPoolContractViolation, "MEM", LogLevel.Error, "内存池契约违规：{Reason}", false, "Kernel.Scheduling"),
        new(LogEvents.ProcessLifecycle, "PRC", LogLevel.Info, "受管子进程{Action}：{SlotKey} PID={Pid}", false, "Kernel.Scheduling"),
        new(LogEvents.ProcessRestartFailed, "PRC", LogLevel.Warn, "子进程异常退出/重启失败：{SlotKey} {Reason}", true, "Kernel.Scheduling"),
        new(LogEvents.ProcessSlotFull, "PRC", LogLevel.Warn, "进程槽位已满：{SlotKey}（上限 {Max}）", false, "Kernel.Scheduling"),
        new(LogEvents.ProcessCleanupFailed, "PRC", LogLevel.Error, "子进程清理失败：{SlotKey} {Reason}", false, "Kernel.Scheduling"),
        new(LogEvents.RealtimeSessionUpdated, "RTC", LogLevel.Debug, "WebRTC 会话更新：{SessionId} 流 {Streams}", true, "Services.Realtime"),
        new(LogEvents.RealtimeKeysLoaded, "RTC", LogLevel.Info, "SRTP 密钥{Action}：加载 {Loaded} 条，跳过 {Skipped}", false, "Services.Realtime"),
        new(LogEvents.RealtimeStreamUndecrypted, "RTC", LogLevel.Warn, "WebRTC 流未解密：{SessionId} 未解密 {Count} 流", true, "Services.Realtime"),
        new(LogEvents.RealtimeAuthFailed, "RTC", LogLevel.Warn, "SRTP 认证失败：{Stream} {Reason}", true, "Modules.Realtime"),
        new(LogEvents.RealtimeReplayError, "RTC", LogLevel.Warn, "SRTP 重放保护拒绝：{Ssrc} {Reason}", true, "Modules.Realtime"),
        new(LogEvents.RealtimeCorrelationAmbiguous, "RTC", LogLevel.Warn, "WebRTC 会话关联歧义：{Reason}", false, "Modules.Realtime"),
        new(LogEvents.RealtimeKeyLoadFailed, "RTC", LogLevel.Error, "SRTP 密钥来源加载失败：{Source} {Reason}", false, "Services.Realtime"),
        new(LogEvents.UpdateCheckCompleted, "UPD", LogLevel.Info, "更新检查/离线校验完成：{Source} 可用={Available}", false, "Services.Update"),
        new(LogEvents.UpdateDownloadCompleted, "UPD", LogLevel.Info, "更新下载/暂存完成：{PlanId} {Bytes} 字节", false, "Services.Update"),
        new(LogEvents.UpdatePlanCreated, "UPD", LogLevel.Info, "更新计划生成：{PlanId} 版本 {Version} 模式 {Mode} 阻塞={Blocked}", false, "Services.Update"),
        new(LogEvents.UpdateApplied, "UPD", LogLevel.Info, "更新/热插拔提交完成：{Component} {Version}", false, "Services.Update"),
        new(LogEvents.UpdateRollbackCompleted, "UPD", LogLevel.Info, "回滚完成：{Target}", false, "Services.Update"),
        new(LogEvents.UpdateRateLimited, "UPD", LogLevel.Warn, "更新源限流/离线回退：{Reason}", false, "Services.Update"),
        new(LogEvents.UpdateEnvironmentBlocked, "UPD", LogLevel.Warn, "更新被环境阻塞/延迟：{Reasons}", false, "Services.Update"),
        new(LogEvents.UpdateDrainTimedOut, "UPD", LogLevel.Warn, "热插拔排空超时：{ComponentId}", false, "Services.Update"),
        new(LogEvents.UpdateVersionRejected, "UPD", LogLevel.Info, "候选版本被拒绝（跳过/固定/渠道）：{Version} {Reason}", false, "Services.Update"),
        new(LogEvents.UpdateVerifyFailed, "UPD", LogLevel.Error, "更新验签/哈希/清单/暂存失败：{Reason}", false, "Services.Update"),
        new(LogEvents.UpdateApplyFailed, "UPD", LogLevel.Error, "更新应用失败：{Reason}", false, "Services.Update"),
        new(LogEvents.UpdateHotSwapFailed, "UPD", LogLevel.Error, "热插拔失败：{ComponentId} {Reason}", false, "Services.Update"),
        new(LogEvents.UpdateRollbackFailed, "UPD", LogLevel.Error, "回滚失败：{Target} {Reason}", false, "Services.Update"),
        new(LogEvents.UpdateIncompatible, "UPD", LogLevel.Error, "版本/插件 API/降级不兼容：{Reason}", false, "Services.Update"),
        new(LogEvents.ModificationPlanCreated, "MOD", LogLevel.Info, "改包计划生成：{PlanId} 通道 {Channel} 算子 {Ops} 项", false, "Services.Modification"),
        new(LogEvents.ModificationPreviewCompleted, "MOD", LogLevel.Info, "改包预览/校验完成：{PlanId} 有效={IsValid} 长度 {Original}→{Modified}", false, "Services.Modification"),
        new(LogEvents.ModificationExecuted, "MOD", LogLevel.Info, "改包执行提交成功：{PlanId} 通道 {Channel} 阶段 {Stage}", false, "Services.Modification"),
        new(LogEvents.ModificationAborted, "MOD", LogLevel.Info, "改包中止：{LineageId} 原因 {Reason}", false, "Services.Modification"),
        new(LogEvents.ModificationValidationFailed, "MOD", LogLevel.Warn, "改包校验失败：{PlanId} 问题 {Issues}", false, "Services.Modification"),
        new(LogEvents.ModificationRepairFailed, "MOD", LogLevel.Error, "改包协议修复失败：{PlanId} {Code}", false, "Modules.Rules"),
        new(LogEvents.ModificationExecutionFailed, "MOD", LogLevel.Error, "改包提交/发送失败：{PlanId} 通道 {Channel} {Reason}", false, "Services.Modification"),
        new(LogEvents.LineageWatchArmed, "LIN", LogLevel.Info, "回抓期望登记：{LineageId} 目标 {Target} 策略 {Policy}", false, "Services.Recapture"),
        new(LogEvents.RecaptureMatched, "LIN", LogLevel.Info, "回抓命中并关联轨迹：{LineageId} 置信度 {Confidence}", false, "Services.Recapture"),
        new(LogEvents.RecaptureAmbiguous, "LIN", LogLevel.Warn, "回抓歧义/活跃期望超限：{Reason}", false, "Services.Recapture"),
        new(LogEvents.RecaptureExpired, "LIN", LogLevel.Warn, "回抓期望过期未命中：{LineageId}", false, "Services.Recapture"),
        new(LogEvents.LineagePersistFailed, "LIN", LogLevel.Warn, "轨迹/改包记录持久化失败：{Reason}", false, "Services.Lineage"),
        new(LogEvents.RecaptureMatchSkipped, "LIN", LogLevel.Debug, "回抓匹配跳过：{Reason}", true, "Services.Recapture"),
        new(LogEvents.RecaptureVerified, "LIN", LogLevel.Info, "回抓验证完成：{LineageId} 判定 {Verdict} 相似度 {Similarity}", false, "Services.Lineage"),
        new(LogEvents.WebHookStateChanged, "HOK", LogLevel.Info, "WebHook 服务{Action}：{Target}", false, "Modules.Automation"),
        new(LogEvents.WebHookDecisionApplied, "HOK", LogLevel.Info, "WebHook 外部决策：{Decision} {Target}", false, "Modules.Automation"),
        new(LogEvents.WebHookTargetFailed, "HOK", LogLevel.Warn, "WebHook 目标失败：{Target} {Reason}", false, "Modules.Automation"),
        new(LogEvents.WebHookBudgetExceeded, "HOK", LogLevel.Warn, "WebHook 超出配额/并发上限，已丢弃：{Reason}", false, "Modules.Automation"),
        new(LogEvents.WebHookProtocolInvalid, "HOK", LogLevel.Warn, "WebHook 返回协议非法：{Reason}", false, "Modules.Automation"),
        new(LogEvents.WebHookRuleInvalid, "HOK", LogLevel.Warn, "WebHook 规则条件无法解析，已跳过：{Expression}", true, "Modules.Automation"),
        new(LogEvents.ForwarderStateChanged, "FWD", LogLevel.Info, "转发器{Action}：{Target} 并发 {Concurrency} 队列 {Capacity}", false, "Modules.Automation"),
        new(LogEvents.ForwarderTargetFailed, "FWD", LogLevel.Warn, "转发目标失败：{Target} {Reason}", false, "Modules.Automation"),
        new(LogEvents.ForwarderQueueDropped, "FWD", LogLevel.Warn, "转发队列已满，丢弃：{Dropped}", false, "Modules.Automation"),
        new(LogEvents.ForwarderCircuitOpen, "FWD", LogLevel.Warn, "转发目标连续失败，熔断 {Seconds} 秒：{Target}", false, "Modules.Automation"),
        new(LogEvents.PluginLoadUnload, "PLG", LogLevel.Info, "插件{Action}：{PluginId}", false, "Modules.Plugins"),
        new(LogEvents.PluginPermissionAudit, "PLG", LogLevel.Info, "插件权限变更：{PluginId} {Permissions}", false, "Modules.Plugins"),
        new(LogEvents.PluginRegistrationRollback, "PLG", LogLevel.Warn, "插件扩展点回滚：{PluginId} {ExtensionPoint}/{Key}", false, "Modules.Plugins"),
        new(LogEvents.PluginLoadFailed, "PLG", LogLevel.Warn, "插件清单/加载失败：{PluginId} {Reason}", false, "Modules.Plugins"),
        new(LogEvents.PluginAutoDisabled, "PLG", LogLevel.Warn, "插件连续失败已自动禁用：{PluginId} 累计 {Failures} 次", false, "Modules.Plugins"),
        new(LogEvents.PluginAnalyzerIsolated, "PLG", LogLevel.Warn, "插件分析器异常隔离：{PluginId} {Reason}", true, "Modules.Plugins"),
        new(LogEvents.PluginHostCrashed, "PLG", LogLevel.Error, "插件进程外宿主崩溃：{PluginId} {Reason}", false, "Modules.Plugins"),
        new(LogEvents.KnowledgeQueryCompleted, "KNW", LogLevel.Info, "知识查询完成：{Mode} 耗时 {ElapsedMs}ms，引用 {Citations} 条", false, "Services.Knowledge"),
        new(LogEvents.KnowledgeTraitsMatched, "KNW", LogLevel.Info, "包特性匹配：包 {PacketId} 命中 {Count} 条", false, "Services.Knowledge"),
        new(LogEvents.KnowledgeBaseLoaded, "KNW", LogLevel.Info, "知识库加载：{Source} 文章 {Articles} 篇，提供者 {Providers} 个", false, "Services.Knowledge"),
        new(LogEvents.KnowledgeProviderFailed, "KNW", LogLevel.Warn, "知识提供者异常已隔离：{ProviderId} {Reason}", true, "Modules.Knowledge"),
        new(LogEvents.KnowledgeRuleFailed, "KNW", LogLevel.Warn, "知识规则解析失败已跳过：{RuleId} {Reason}", true, "Modules.Knowledge"),
        new(LogEvents.KnowledgeCitationRemoved, "KNW", LogLevel.Warn, "引用校验剔除 {Removed} 条无效引用：{Mode}", false, "Modules.Knowledge"),
        new(LogEvents.KnowledgeLlmFallback, "KNW", LogLevel.Warn, "LLM 润色不可用已回退离线：{Reason}", false, "Modules.Knowledge"),
        new(LogEvents.KnowledgeGapRecorded, "KNW", LogLevel.Debug, "知识缺口已记录：{Question}", true, "Modules.Knowledge"),
        new(LogEvents.KnowledgePackInvalid, "KNW", LogLevel.Error, "知识内容包校验失败：{Reason}", false, "Modules.Knowledge"),
        new(LogEvents.TunnelDeviceConnected, "TUN", LogLevel.Info, "隧道设备{Action}：{DeviceId} @ {Address}", false, "Services.Tunnel"),
        new(LogEvents.TunnelHeartbeatMissed, "TUN", LogLevel.Warn, "隧道心跳超时 / 设备掉线：{DeviceId} {Reason}", false, "Services.Tunnel"),
        new(LogEvents.TunnelFrameInvalid, "TUN", LogLevel.Warn, "隧道帧格式错误：{Reason}", true, "Modules.Tunnel"),
        new(LogEvents.TunnelConverterFailed, "TUN", LogLevel.Warn, "隧道转换器异常：{Reason}", true, "Modules.Tunnel"),
        new(LogEvents.TunnelDeviceCreateFailed, "TUN", LogLevel.Error, "TUN 设备创建失败：{Reason}", false, "Modules.Tunnel"),
        new(LogEvents.DevicePairingActivity, "BRG", LogLevel.Info, "设备配对{Action}：{DeviceName}", false, "Services.Device"),
        new(LogEvents.AdbCommandFailed, "BRG", LogLevel.Warn, "ADB 命令失败：{Serial} {Reason}", true, "Modules.DeviceBridge"),
        new(LogEvents.CertificatePortalFailed, "BRG", LogLevel.Warn, "证书门户{Action}失败：{Reason}", false, "Services.Device"),
        new(LogEvents.RemoteAgentActivity, "RMT", LogLevel.Info, "远程 Agent {Action}：{AgentId} @ {Endpoint}", false, "Services.Remote"),
        new(LogEvents.RemoteAgentDisconnected, "RMT", LogLevel.Warn, "远程 Agent 断开：{AgentId} {Reason}", false, "Services.Remote"),
        new(LogEvents.RemoteAuthFailed, "RMT", LogLevel.Error, "远程源认证失败：{Kind} {Endpoint}", false, "Modules.Remote"),
        new(LogEvents.AnalysisStarted, "ANL", LogLevel.Info, "包分析开始：{Kind} 范围 {Scope}", false, "Services.Analysis"),
        new(LogEvents.AnalysisCompleted, "ANL", LogLevel.Info, "包分析完成：{Kind} 耗时 {ElapsedMs}ms 洞察 {Count} 条 引擎 {Engine}", false, "Services.Analysis"),
        new(LogEvents.AnalyzerFailed, "ANL", LogLevel.Warn, "分析器异常/超时已跳过：{AnalyzerId} {Reason}", true, "Modules.Ai"),
        new(LogEvents.AnalysisLlmFailed, "ANL", LogLevel.Warn, "LLM 分析失败已回退离线：{Playbook} {Reason}", false, "Modules.Ai"),
        new(LogEvents.InsightDropped, "ANL", LogLevel.Warn, "证据校验剔除洞察 {Dropped} 条：{Playbook}", false, "Modules.Ai"),
        new(LogEvents.AnalysisInputTrimmed, "ANL", LogLevel.Warn, "分析输入超预算已裁剪：{Before}→{After}", false, "Services.Analysis"),
        new(LogEvents.AnalysisScopeEmpty, "ANL", LogLevel.Info, "分析范围为空，返回空报告：{Kind}", false, "Services.Analysis"),
        new(LogEvents.ContextMenuOpened, "CTX", LogLevel.Debug, "菜单打开：{TargetKind} 项 {ItemCount} 插件项 {PluginItemCount} 降级 {Degraded} 耗时 {ElapsedMs}ms", true, "Services.ContextMenu"),
        new(LogEvents.ContextMenuCommandExecuted, "CTX", LogLevel.Info, "菜单命令执行完成：{CommandId} 目标 {TargetKind} 成功 {Success} 耗时 {ElapsedMs}ms", false, "Application.ContextMenu"),
        new(LogEvents.ContextMenuOverBudget, "CTX", LogLevel.Debug, "菜单构建超预算：核心 {CoreMs}ms 插件 {PluginMs}ms 截断 {TruncatedCount}", true, "Services.ContextMenu"),
        new(LogEvents.ContextMenuProviderFailed, "CTX", LogLevel.Warn, "插件菜单 provider 失败/冲突已跳过：{ProviderId} {Reason}", true, "Services.ContextMenu"),
        new(LogEvents.ContextMenuPluginCommandFailed, "CTX", LogLevel.Warn, "插件菜单命令执行失败：{CommandId} {ErrorKind}", false, "Application.ContextMenu"),
        new(LogEvents.ContextMenuInvalidCommand, "CTX", LogLevel.Warn, "菜单命令被拒绝：{CommandId} {Reason}", false, "Application.ContextMenu"),
        new(LogEvents.LogFanoutDropped, "DIA", LogLevel.Warn, "日志落点/队列丢弃 {Dropped} 条（{Sink}）", true, "Kernel.Logging"),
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

namespace NetLens.Kernel.Scheduling;

/// <summary>模块懒加载原因（用于审计与卸载策略；主文档 §3.6.1）。</summary>
public enum ModuleLoadReason
{
    /// <summary>启动阶段加载。</summary>
    Startup,

    /// <summary>用户操作触发。</summary>
    UserAction,

    /// <summary>抓包模式触发。</summary>
    CaptureMode,

    /// <summary>服务按需请求。</summary>
    ServiceDemand,

    /// <summary>后台预热/维护触发。</summary>
    Background,
}

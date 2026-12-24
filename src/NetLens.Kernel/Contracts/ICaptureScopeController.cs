namespace NetLens.Kernel.Contracts;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>
/// 会话中应用抓包范围控制器（主文档 §21.7.2 / §3）：维护进行中抓包会话的
/// <see cref="AppCaptureScope"/>，支持在抓包不中断、已分配序号不变的前提下原子替换目标/排除项。
/// 实现由服务层提供（进程内）；未启用应用范围的会话以“活动但无范围”登记，用于区分“未在抓包”与“非应用模式”。
/// </summary>
public interface ICaptureScopeController
{
    /// <summary>会话当前是否处于抓包中（含未启用应用范围的会话）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    bool IsCapturing(long sessionId);

    /// <summary>读取会话当前生效的应用抓包范围；会话不活动或未启用应用范围时返回 <c>null</c>。</summary>
    /// <param name="sessionId">会话 ID。</param>
    AppCaptureScope? CurrentScope(long sessionId);

    /// <summary>
    /// 原子替换会话的应用抓包范围（幂等；仅影响后续包，不改变已落库包与序号）。
    /// 失败返回结构化错误：<c>capture.app.invalid_session</c> / <c>capture.app.no_target</c> /
    /// <c>capture.app.session_not_active</c> / <c>capture.app.scope_not_enabled</c>。
    /// </summary>
    /// <param name="sessionId">会话 ID。</param>
    /// <param name="scope">新的不可变应用抓包范围。</param>
    Result<AppCaptureScope> UpdateScope(long sessionId, AppCaptureScope scope);
}

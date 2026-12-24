namespace NetLens.Services.Capture;

using System.Collections.Concurrent;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Capture;

/// <summary>
/// 进程内应用抓包范围控制器（<see cref="ICaptureScopeController"/> 的实现）：
/// 以会话 ID 登记进行中的抓包（应用模式挂接 <see cref="AppScopeFilter"/>，网卡模式登记 <c>null</c> 占位），
/// 目标热更新只做 <see cref="AppScopeFilter.UpdateScope"/> 原子替换范围，不中断抓包、不改变已有包与序号。
/// 线程安全：登记表为并发字典；范围对象不可变，由过滤器侧以引用替换并延迟到读取循环重建目标集合。
/// </summary>
public sealed class CaptureScopeController : ICaptureScopeController
{
    private readonly ConcurrentDictionary<long, SessionEntry> _sessions = new();

    /// <inheritdoc />
    public bool IsCapturing(long sessionId) => sessionId > 0 && _sessions.ContainsKey(sessionId);

    /// <inheritdoc />
    public AppCaptureScope? CurrentScope(long sessionId) =>
        sessionId > 0 && _sessions.TryGetValue(sessionId, out var entry)
            ? entry.Filter?.Scope
            : null;

    /// <summary>
    /// 读取会话当前挂接的应用范围过滤器（诊断只读：范围外丢弃 / 未解析丢弃 / 流归属表快照）。
    /// 会话未在抓包或为网卡模式（未启用应用范围）时返回 <c>null</c>。
    /// </summary>
    /// <param name="sessionId">会话 ID。</param>
    public AppScopeFilter? CurrentFilter(long sessionId) =>
        sessionId > 0 && _sessions.TryGetValue(sessionId, out var entry) ? entry.Filter : null;

    /// <summary>
    /// 登记进行中的抓包会话（由 <see cref="CaptureService"/> 在会话创建后调用）。
    /// 同一会话重复登记时覆盖旧条目；<paramref name="filter"/> 为 <c>null</c> 表示网卡模式（未启用应用范围）。
    /// </summary>
    /// <param name="sessionId">会话 ID（须为正整数）。</param>
    /// <param name="filter">应用范围过滤器；网卡模式为 <c>null</c>。</param>
    public void Register(long sessionId, AppScopeFilter? filter)
    {
        if (sessionId > 0)
        {
            _sessions[sessionId] = new SessionEntry(filter);
        }
    }

    /// <summary>注销抓包会话（由 <see cref="CaptureService"/> 在收尾 <c>finally</c> 中调用，重复注销无副作用）。</summary>
    /// <param name="sessionId">会话 ID。</param>
    public void Unregister(long sessionId)
    {
        if (sessionId > 0)
        {
            _sessions.TryRemove(sessionId, out _);
        }
    }

    /// <inheritdoc />
    public Result<AppCaptureScope> UpdateScope(long sessionId, AppCaptureScope scope)
    {
        if (sessionId <= 0)
        {
            return Result<AppCaptureScope>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "capture.app.invalid_session",
                $"会话 ID 非法：{sessionId}。"));
        }

        if (scope is null || scope.IsEmpty)
        {
            return Result<AppCaptureScope>.Failure(new ErrorInfo(
                ErrorKind.Validation,
                "capture.app.no_target",
                "至少指定一个应用目标（不支持清空目标或静默切换为全量抓包）。",
                Hint: "如需更换目标请提供新的应用选择；结束抓包请使用停止操作。"));
        }

        if (!_sessions.TryGetValue(sessionId, out var entry))
        {
            return Result<AppCaptureScope>.Failure(new ErrorInfo(
                ErrorKind.NotFound,
                "capture.app.session_not_active",
                $"会话未在抓包或已结束：{sessionId}。",
                Hint: "目标热更新仅对正在进行的抓包会话生效；运行 netlens list 查看会话。"));
        }

        if (entry.Filter is null)
        {
            return Result<AppCaptureScope>.Failure(new ErrorInfo(
                ErrorKind.Unsupported,
                "capture.app.scope_not_enabled",
                $"会话不是按应用抓包，无法动态变更目标：{sessionId}。",
                Hint: "请重新按应用抓包（capture --app）后再调整目标；不会静默切换为全量抓包。"));
        }

        entry.Filter.UpdateScope(scope);
        return Result<AppCaptureScope>.Success(scope);
    }

    private sealed record SessionEntry(AppScopeFilter? Filter);
}

namespace NetLens.Kernel.Models;

/// <summary>脚本源码（M17）。</summary>
/// <param name="Language">脚本语言（csharp / python / javascript）。</param>
/// <param name="Source">源码文本。</param>
/// <param name="EntryPoint">入口函数（可空）。</param>
public sealed record ScriptSource(string Language, string Source, string? EntryPoint = null);

/// <summary>脚本宿主能力声明。</summary>
public sealed record ScriptHostCapabilities(
    bool RequiresDynamicCode = false,
    bool RequiresDynamicLoading = false,
    bool SupportsDebug = false);

/// <summary>脚本钩子上下文（只带引用与元数据，不默认携带载荷原文）。</summary>
public sealed record ScriptHookContext(
    long? SessionId = null,
    long? PacketId = null,
    string? Phase = null,
    IReadOnlyDictionary<string, string>? Variables = null);

/// <summary>脚本执行结果。</summary>
public sealed record ScriptHookResult(
    bool Success,
    string? Output = null,
    string? Error = null,
    bool TimedOut = false,
    IReadOnlyDictionary<string, string>? Variables = null);

/// <summary>编译后的脚本（不可变；<see cref="Error"/> 非空表示编译失败）。</summary>
public sealed record CompiledScript(
    string Id,
    ScriptSource Source,
    object? Artifact = null,
    string? Error = null)
{
    /// <summary>是否编译成功。</summary>
    public bool IsSuccess => Error is null;
}

/// <summary>脚本宿主契约（M17）：每种语言一个实现，负责编译与执行（带超时与隔离）。</summary>
public interface IScriptHost
{
    /// <summary>宿主标识（csharp / python / javascript）。</summary>
    string Id { get; }

    /// <summary>能力声明。</summary>
    ScriptHostCapabilities Capabilities { get; }

    /// <summary>编译脚本；失败返回带中文原因的结果，不抛异常。</summary>
    Task<CompiledScript> CompileAsync(ScriptSource source, CancellationToken ct = default);

    /// <summary>执行脚本；超时 / 异常转为失败结果。</summary>
    ValueTask<ScriptHookResult> RunAsync(CompiledScript script, ScriptHookContext context, CancellationToken ct = default);
}

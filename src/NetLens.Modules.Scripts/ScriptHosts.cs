namespace NetLens.Modules.Scripts;

using NetLens.Kernel.Models;

/// <summary>默认脚本宿主表（M17）：C# / Python / JavaScript 三个宿主骨架。</summary>
public static class ScriptHostCatalog
{
    /// <summary>C# 脚本宿主标识。</summary>
    public const string CSharp = "csharp";

    /// <summary>Python 脚本宿主标识。</summary>
    public const string Python = "python";

    /// <summary>JavaScript 脚本宿主标识。</summary>
    public const string JavaScript = "javascript";

    /// <summary>创建默认宿主表（语言标识不区分大小写）。</summary>
    public static IReadOnlyDictionary<string, IScriptHost> CreateDefaults() =>
        new Dictionary<string, IScriptHost>(StringComparer.OrdinalIgnoreCase)
        {
            [CSharp] = new RoslynScriptHost(),
            [Python] = new PythonScriptHost(),
            [JavaScript] = new JintScriptHost(),
        };
}

/// <summary>脚本宿主未接入基类：能力声明为真，但编译与执行返回带中文原因的失败结果。</summary>
public abstract class UnavailableScriptHost : IScriptHost
{
    /// <inheritdoc />
    public abstract string Id { get; }

    /// <inheritdoc />
    public abstract ScriptHostCapabilities Capabilities { get; }

    /// <summary>未接入原因（中文，含组件名）。</summary>
    protected abstract string UnavailableReason { get; }

    /// <inheritdoc />
    public Task<CompiledScript> CompileAsync(ScriptSource source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(new CompiledScript(Guid.NewGuid().ToString("N"), source, Artifact: null, Error: UnavailableReason));
    }

    /// <inheritdoc />
    public ValueTask<ScriptHookResult> RunAsync(CompiledScript script, ScriptHookContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(context);
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new ScriptHookResult(false, Error: script.Error ?? UnavailableReason));
    }
}

/// <summary>C# 脚本宿主（Roslyn，未接入）：需要动态代码与动态加载。</summary>
public sealed class RoslynScriptHost : UnavailableScriptHost
{
    /// <inheritdoc />
    public override string Id => ScriptHostCatalog.CSharp;

    /// <inheritdoc />
    public override ScriptHostCapabilities Capabilities { get; } = new(RequiresDynamicCode: true, RequiresDynamicLoading: true, SupportsDebug: true);

    /// <inheritdoc />
    protected override string UnavailableReason => "C# 脚本宿主（Roslyn）未接入：当前版本仅提供宿主骨架，未包含 Roslyn 编译组件。";
}

/// <summary>Python 脚本宿主（未接入）：需要动态代码（外部 python 进程）。</summary>
public sealed class PythonScriptHost : UnavailableScriptHost
{
    /// <inheritdoc />
    public override string Id => ScriptHostCatalog.Python;

    /// <inheritdoc />
    public override ScriptHostCapabilities Capabilities { get; } = new(RequiresDynamicCode: true, RequiresDynamicLoading: false, SupportsDebug: false);

    /// <inheritdoc />
    protected override string UnavailableReason => "Python 脚本宿主未接入：当前版本未包含外部 python 桥接进程。";
}

/// <summary>JavaScript 脚本宿主（Jint，未接入）：纯解释执行，不需要动态代码。</summary>
public sealed class JintScriptHost : UnavailableScriptHost
{
    /// <inheritdoc />
    public override string Id => ScriptHostCatalog.JavaScript;

    /// <inheritdoc />
    public override ScriptHostCapabilities Capabilities { get; } = new(RequiresDynamicCode: false, RequiresDynamicLoading: false, SupportsDebug: false);

    /// <inheritdoc />
    protected override string UnavailableReason => "JavaScript 脚本宿主（Jint）未接入：当前版本仅提供宿主骨架，未包含 Jint 组件。";
}

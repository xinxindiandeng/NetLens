namespace NetLens.Modules.Scripts;

using NetLens.Kernel.Models;

/// <summary>脚本引擎选项。</summary>
/// <param name="DefaultTimeoutMs">默认执行超时（毫秒，默认 1000）。</param>
/// <param name="FailOpen">失败是否放行（true 表示脚本失败不阻断规则后续动作）。</param>
public sealed record ScriptEngineOptions(int DefaultTimeoutMs = 1000, bool FailOpen = true);

/// <summary>
/// 脚本引擎（M17）：按脚本语言路由到宿主，统一处理编译、执行超时（默认 1 秒）与异常转失败结果；
/// 不缓存编译产物（宿主骨架阶段每次编译独立）。线程安全：仅读宿主字典。
/// </summary>
public sealed class ScriptEngine
{
    private readonly Dictionary<string, IScriptHost> _hosts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ScriptEngineOptions _options;

    /// <summary>由宿主表与选项构造（语言键不区分大小写；缺省注册三个默认宿主）。</summary>
    /// <param name="hosts">宿主表（缺省 <see cref="ScriptHostCatalog.CreateDefaults"/>）。</param>
    /// <param name="options">引擎选项（缺省默认选项）。</param>
    public ScriptEngine(IReadOnlyDictionary<string, IScriptHost>? hosts = null, ScriptEngineOptions? options = null)
    {
        _options = options ?? new ScriptEngineOptions();
        if (_options.DefaultTimeoutMs <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "默认脚本超时必须大于 0 毫秒。");
        }

        foreach (var (key, host) in hosts ?? ScriptHostCatalog.CreateDefaults())
        {
            ArgumentNullException.ThrowIfNull(host);
            _hosts[key] = host;
            _hosts[host.Id] = host;
        }
    }

    /// <summary>已注册宿主（按语言标识，不区分大小写）。</summary>
    public IReadOnlyDictionary<string, IScriptHost> Hosts => _hosts;

    /// <summary>引擎选项。</summary>
    public ScriptEngineOptions Options => _options;

    /// <summary>创建默认引擎（三个宿主骨架）。</summary>
    public static ScriptEngine CreateDefault(ScriptEngineOptions? options = null) => new(null, options);

    /// <summary>列出各宿主的声明（供规则服务/UI 展示可用性）。</summary>
    public IReadOnlyList<ScriptHostInfo> GetHostInfos()
    {
        List<ScriptHostInfo> list = [];
        foreach (var host in _hosts.Values.Distinct())
        {
            var capability = host.Capabilities;
            var text = $"动态代码={capability.RequiresDynamicCode}；动态加载={capability.RequiresDynamicLoading}；调试={capability.SupportsDebug}";
            list.Add(new ScriptHostInfo(host.Id, host.Id, Available: true, text, UnavailableReason: null));
        }

        list.Sort((left, right) => string.CompareOrdinal(left.Id, right.Id));
        return list;
    }

    /// <summary>按语言编译脚本；不支持的宿主或空源码返回带中文原因的失败结果，不抛异常。</summary>
    /// <param name="source">脚本源码。</param>
    /// <param name="ct">取消令牌。</param>
    public async Task<CompiledScript> CompileAsync(ScriptSource source, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        ct.ThrowIfCancellationRequested();
        var id = Guid.NewGuid().ToString("N");
        if (string.IsNullOrWhiteSpace(source.Source))
        {
            return new CompiledScript(id, source, Error: "脚本源码不能为空。");
        }

        if (!_hosts.TryGetValue(source.Language?.Trim() ?? string.Empty, out var host))
        {
            return new CompiledScript(id, source, Error: $"不支持的脚本语言：{source.Language}。");
        }

        try
        {
            return await host.CompileAsync(source, ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new CompiledScript(id, source, Error: $"脚本编译异常：{ex.Message}");
        }
    }

    /// <summary>执行已编译脚本；超时 / 异常 / 未编译成功均返回失败结果（不抛异常，取消除外）。</summary>
    /// <param name="script">已编译脚本。</param>
    /// <param name="context">钩子上下文。</param>
    /// <param name="ct">取消令牌。</param>
    public async ValueTask<ScriptHookResult> RunAsync(CompiledScript script, ScriptHookContext context, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        ArgumentNullException.ThrowIfNull(context);
        ct.ThrowIfCancellationRequested();
        if (!script.IsSuccess)
        {
            return new ScriptHookResult(false, Error: script.Error ?? "脚本未编译成功。");
        }

        if (!_hosts.TryGetValue(script.Source.Language?.Trim() ?? string.Empty, out var host))
        {
            return new ScriptHookResult(false, Error: $"不支持的脚本语言：{script.Source.Language}。");
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(_options.DefaultTimeoutMs);
        try
        {
            return await host.RunAsync(script, context, timeoutCts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new ScriptHookResult(false, Error: $"脚本执行超时（{_options.DefaultTimeoutMs} ms）。", TimedOut: true);
        }
        catch (Exception ex)
        {
            return new ScriptHookResult(false, Error: $"脚本宿主异常：{ex.Message}");
        }
    }

    /// <summary>在请求阶段执行脚本（<see cref="ScriptHookContext.Phase"/> 设为 <c>request</c>）。</summary>
    public ValueTask<ScriptHookResult> RunOnRequestAsync(CompiledScript script, ScriptHookContext? context = null, CancellationToken ct = default) =>
        RunAsync(script, WithPhase(context, "request"), ct);

    /// <summary>在响应阶段执行脚本（<see cref="ScriptHookContext.Phase"/> 设为 <c>response</c>）。</summary>
    public ValueTask<ScriptHookResult> RunOnResponseAsync(CompiledScript script, ScriptHookContext? context = null, CancellationToken ct = default) =>
        RunAsync(script, WithPhase(context, "response"), ct);

    /// <summary>在原始包阶段执行脚本（<see cref="ScriptHookContext.Phase"/> 设为 <c>packet</c>）。</summary>
    public ValueTask<ScriptHookResult> RunOnPacketAsync(CompiledScript script, ScriptHookContext? context = null, CancellationToken ct = default) =>
        RunAsync(script, WithPhase(context, "packet"), ct);

    private static ScriptHookContext WithPhase(ScriptHookContext? context, string phase) =>
        (context ?? new ScriptHookContext()) with { Phase = phase };
}

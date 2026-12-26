namespace NetLens.Services.Ai;

using NetLens.Kernel.Contracts;

/// <summary>
/// AI Provider 注册表（M13）：按标识登记远程 Provider，供 <see cref="AiEngineRouter"/> 按名选择。
/// 只做映射，不联网、不探测可用性；ponytail: 无锁，约定只在启动期登记、运行期只读，需要热插拔时再加锁。
/// </summary>
public sealed class AiProviderRegistry
{
    private readonly Dictionary<string, IAiEngine> _engines = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>已登记标识（按登记顺序快照）。</summary>
    public IReadOnlyList<string> Names => [.. _engines.Keys];

    /// <summary>已登记数量。</summary>
    public int Count => _engines.Count;

    /// <summary>登记 Provider；标识为空、Provider 为空或标识重复返回 <c>false</c>（不覆盖已登记项）。</summary>
    /// <param name="id">稳定标识（不区分大小写）。</param>
    /// <param name="engine">Provider 实现。</param>
    public bool Register(string id, IAiEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        return _engines.TryAdd(id.Trim(), engine);
    }

    /// <summary>登记或替换 Provider（设置保存后重建引擎时使用）；标识为空返回 <c>false</c>。</summary>
    /// <param name="id">稳定标识（不区分大小写）。</param>
    /// <param name="engine">Provider 实现。</param>
    public bool RegisterOrReplace(string id, IAiEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        if (string.IsNullOrWhiteSpace(id))
        {
            return false;
        }

        _engines[id.Trim()] = engine;
        return true;
    }

    /// <summary>按标识取 Provider；标识为空或未登记返回 <c>false</c>。</summary>
    /// <param name="id">标识（不区分大小写）。</param>
    /// <param name="engine">取到的 Provider。</param>
    public bool TryGet(string? id, out IAiEngine engine)
    {
        if (!string.IsNullOrWhiteSpace(id) && _engines.TryGetValue(id.Trim(), out var found))
        {
            engine = found;
            return true;
        }

        engine = OfflineAiEngine.Instance;
        return false;
    }
}

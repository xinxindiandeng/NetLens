namespace NetLens.Kernel.Capabilities;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>
/// 模块注册表最小实现（主文档 §3.6.1 / §16.2）：显式登记模块实例与描述符（无反射/程序集扫描），
/// 支持单飞加载、按触发时机加载与卸载；加载失败隔离并记 <c>SCH-2002</c>，不抛出到调用方。
/// 说明：组合根在构建组件图后通过 <see cref="Attach"/> 注入 <see cref="ModuleContext"/>，
/// 未附加上下文时仅执行 <see cref="IModule.StartAsync"/>（不调用 <see cref="IModule.InitializeAsync"/>）。
/// </summary>
public sealed class InMemoryModuleRegistry : IModuleRegistry
{
    private const string Category = "NetLens.Kernel.Capabilities.InMemoryModuleRegistry";

    private readonly object _sync = new();
    private readonly Dictionary<string, IModule> _modules = new(StringComparer.Ordinal);
    private readonly List<IModuleDescriptor> _descriptors;
    private readonly List<string> _loaded = [];
    private readonly Dictionary<string, Task<IModule?>> _loading = new(StringComparer.Ordinal);
    private readonly ILogSink _log;
    private ModuleContext? _context;

    /// <summary>创建模块注册表。</summary>
    /// <param name="modules">模块实例集合（ID 不得重复）。</param>
    /// <param name="log">日志落点（可选）。</param>
    public InMemoryModuleRegistry(IEnumerable<IModule> modules, ILogSink? log = null)
    {
        ArgumentNullException.ThrowIfNull(modules);
        _log = log ?? NullLogSink.Instance;
        var list = new List<IModuleDescriptor>();
        foreach (var module in modules)
        {
            ArgumentNullException.ThrowIfNull(module);
            var id = module.Descriptor.Id;
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("模块描述符 ID 不能为空。", nameof(modules));
            }

            if (_modules.ContainsKey(id))
            {
                throw new ArgumentException($"模块 ID 重复：{id}。", nameof(modules));
            }

            _modules[id] = module;
            list.Add(module.Descriptor);
        }

        _descriptors = list;
    }

    /// <inheritdoc />
    public IReadOnlyList<IModuleDescriptor> Descriptors => _descriptors;

    /// <inheritdoc />
    public IReadOnlySet<string> Loaded
    {
        get
        {
            lock (_sync)
            {
                return new HashSet<string>(_loaded, StringComparer.Ordinal);
            }
        }
    }

    /// <summary>附加模块上下文（在组件图构建完成后由组合根调用）。</summary>
    /// <param name="context">模块上下文。</param>
    public void Attach(ModuleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        lock (_sync)
        {
            _context = context;
        }
    }

    /// <inheritdoc />
    public async ValueTask<IModule?> EnsureLoadedAsync(string moduleId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(moduleId))
        {
            return null;
        }

        Task<IModule?> loading;
        IModule module;
        lock (_sync)
        {
            if (!_modules.TryGetValue(moduleId, out module!))
            {
                return null;
            }

            if (_loaded.Contains(moduleId))
            {
                return module;
            }

            if (!_loading.TryGetValue(moduleId, out loading!))
            {
                loading = LoadCoreAsync(module, ct);
                _loading[moduleId] = loading;
            }
        }

        try
        {
            return await loading.ConfigureAwait(false);
        }
        finally
        {
            lock (_sync)
            {
                if (_loading.TryGetValue(moduleId, out var current) && ReferenceEquals(current, loading))
                {
                    _loading.Remove(moduleId);
                }
            }
        }
    }

    /// <inheritdoc />
    public bool IsLoaded(string moduleId)
    {
        lock (_sync)
        {
            return _loaded.Contains(moduleId);
        }
    }

    /// <inheritdoc />
    public async ValueTask LoadByTriggerAsync(ModuleLoadTrigger trigger, object? triggerArg, CancellationToken ct)
    {
        _ = triggerArg;
        foreach (var descriptor in _descriptors)
        {
            if (descriptor.LoadTrigger != trigger || IsLoaded(descriptor.Id))
            {
                continue;
            }

            await EnsureLoadedAsync(descriptor.Id, ct).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask UnloadAsync(string moduleId, CancellationToken ct)
    {
        IModule? module = null;
        lock (_sync)
        {
            if (_loaded.Contains(moduleId))
            {
                _modules.TryGetValue(moduleId, out module);
            }
        }

        if (module is null)
        {
            return;
        }

        try
        {
            await module.StopAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Write(new LogEntry(DateTimeOffset.UtcNow, LogLevel.Warn, Category, LogEvents.SchedulerComponentFailed, $"模块停止失败：{moduleId} {ex.GetType().Name}", ex));
        }
        finally
        {
            lock (_sync)
            {
                _loaded.Remove(moduleId);
            }
        }
    }

    private async Task<IModule?> LoadCoreAsync(IModule module, CancellationToken ct)
    {
        var id = module.Descriptor.Id;
        try
        {
            ModuleContext? context;
            lock (_sync)
            {
                context = _context;
            }

            if (context is not null)
            {
                await module.InitializeAsync(context, ct).ConfigureAwait(false);
            }

            await module.StartAsync(ct).ConfigureAwait(false);
            lock (_sync)
            {
                if (!_loaded.Contains(id))
                {
                    _loaded.Add(id);
                }
            }

            return module;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _log.Write(new LogEntry(DateTimeOffset.UtcNow, LogLevel.Warn, Category, LogEvents.SchedulerComponentFailed, $"模块加载失败：{id} {ex.GetType().Name}", ex));
            return null;
        }
    }
}

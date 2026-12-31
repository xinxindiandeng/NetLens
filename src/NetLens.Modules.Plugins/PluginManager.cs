namespace NetLens.Modules.Plugins;

using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;

/// <summary>
/// 插件管理器（§14.2）：扫描插件目录、校验清单、权限门控与 <c>plugin-grants.json</c> 持久化、
/// 声明式 / 进程内 DotNet 加载（单飞 + 可卸载 <see cref="PluginLoadContext"/>）、LIFO 卸载回滚、
/// 失败计数与自动禁用（<c>PLG-2001</c> / <c>PLG-2002</c>）。
/// <para>进程外宿主（<see cref="PluginKind.ProcessIsolated"/>）、格式中心 / 分析器表 / 数据访问门禁仍为后续。</para>
/// </summary>
public sealed class PluginManager : IPluginHost
{
    private const string Category = "Modules.Plugins";
    private static readonly JsonSerializerOptions GrantJsonOptions = new() { WriteIndented = true };

    private readonly object _sync = new();
    private readonly PluginManifestLoader _loader = new();
    private readonly Version _hostVersion;
    private readonly int _maxPlugins;
    private readonly int _crashDisableThreshold;
    private readonly ModuleLogContext? _log;
    private readonly IClock _clock;
    private readonly string _grantsPath;
    private readonly ConcurrentDictionary<string, Lazy<Task<PluginInfo>>> _loading = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Entry> _plugins = new(StringComparer.Ordinal);
    private Dictionary<string, PluginPermissions> _grants;

    /// <summary>创建插件管理器。</summary>
    /// <param name="pluginsDirectory">插件根目录（<c>plugins/</c>）。</param>
    /// <param name="hostVersion">宿主版本（用于最小宿主版本判定；缺省 3.68.0）。</param>
    /// <param name="maxPlugins">单次发现的最大插件数。</param>
    /// <param name="log">日志落点（可选）。</param>
    /// <param name="clock">时钟（可选，日志时间戳用）。</param>
    /// <param name="grantsPath">权限授权文件路径（缺省 <c>&lt;pluginsDirectory&gt;/plugin-grants.json</c>）。</param>
    /// <param name="crashDisableThreshold">连续失败自动禁用阈值（缺省 3）。</param>
    public PluginManager(
        string pluginsDirectory,
        Version? hostVersion = null,
        int maxPlugins = 32,
        ILogSink? log = null,
        IClock? clock = null,
        string? grantsPath = null,
        int crashDisableThreshold = 3)
    {
        ArgumentNullException.ThrowIfNull(pluginsDirectory);
        PluginsDirectory = pluginsDirectory;
        _hostVersion = hostVersion ?? new Version(3, 68, 0);
        _maxPlugins = maxPlugins;
        _log = log is null ? null : new ModuleLogContext(log, "M15", Category);
        _clock = clock ?? SystemClock.Instance;
        _grantsPath = grantsPath ?? Path.Combine(pluginsDirectory, "plugin-grants.json");
        _crashDisableThreshold = crashDisableThreshold;
        _grants = LoadGrants();
    }

    /// <summary>插件根目录（<c>plugins/</c>）。</summary>
    public string PluginsDirectory { get; }

    /// <summary>授权文件路径。</summary>
    public string GrantsPath => _grantsPath;

    /// <inheritdoc />
    public IReadOnlyList<PluginInfo> List()
    {
        lock (_sync)
        {
            return [.. _plugins.Values.Select(e => e.Info).OrderBy(p => p.Id, StringComparer.Ordinal)];
        }
    }

    /// <summary>全部已加载插件的扩展点快照。</summary>
    public IReadOnlyList<PluginExtension> Extensions()
    {
        lock (_sync)
        {
            return [.. _plugins.Values
                .Where(e => e.Registration is not null)
                .SelectMany(e => e.Registration!.Extensions)];
        }
    }

    /// <summary>指定已加载插件的扩展点快照。</summary>
    public IReadOnlyList<PluginExtension> Extensions(string pluginId)
    {
        lock (_sync)
        {
            return _plugins.TryGetValue(pluginId, out var entry) && entry.Registration is not null
                ? [.. entry.Registration.Extensions]
                : [];
        }
    }

    /// <summary>当前已授予某插件的权限（未授权返回 <see cref="PluginPermissions.None"/>）。</summary>
    public PluginPermissions GrantedPermissions(string pluginId)
    {
        lock (_sync)
        {
            return _grants.GetValueOrDefault(pluginId) ?? PluginPermissions.None;
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<PluginInfo>> DiscoverAsync(CancellationToken ct = default)
    {
        var found = new Dictionary<string, Entry>(StringComparer.Ordinal);
        if (Directory.Exists(PluginsDirectory))
        {
            var directories = Directory.GetDirectories(PluginsDirectory);
            Array.Sort(directories, StringComparer.Ordinal);
            foreach (var directory in directories)
            {
                ct.ThrowIfCancellationRequested();
                if (found.Count >= _maxPlugins)
                {
                    break;
                }

                var manifestPath = Path.Combine(directory, "plugin.json");
                if (!File.Exists(manifestPath))
                {
                    continue;
                }

                var folder = Path.GetFileName(directory);
                var bytes = await File.ReadAllBytesAsync(manifestPath, ct).ConfigureAwait(false);
                var manifest = _loader.Parse(bytes, out var error);
                if (manifest is null)
                {
                    found[folder] = new Entry
                    {
                        Folder = directory,
                        Manifest = null,
                        Info = new PluginInfo(folder, folder, "0.0.0", PluginKind.Declarative, PluginState.Failed, [], FailureCount: 1, LastError: error),
                    };
                    continue;
                }

                var entry = new Entry { Folder = directory, Manifest = manifest };
                entry.Info = Evaluate(entry, manifest);
                found[manifest.Id] = entry;
            }
        }

        lock (_sync)
        {
            _plugins.Clear();
            foreach (var (id, entry) in found)
            {
                _plugins[id] = entry;
            }

            return [.. _plugins.Values.Select(e => e.Info).OrderBy(p => p.Id, StringComparer.Ordinal)];
        }
    }

    /// <inheritdoc />
    public Task<PluginInfo> LoadAsync(string pluginId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(pluginId))
        {
            return Task.FromResult(FailureInfo(pluginId ?? string.Empty, "PLG-2001 插件 Id 为空"));
        }

        var lazy = _loading.GetOrAdd(
            pluginId,
            id => new Lazy<Task<PluginInfo>>(() => LoadCoreAsync(id, ct), LazyThreadSafetyMode.ExecutionAndPublication));
        return AwaitAndCleanupAsync(pluginId, lazy, ct);
    }

    /// <inheritdoc />
    public Task<PluginInfo> UnloadAsync(string pluginId, CancellationToken ct = default)
    {
        Entry? entry;
        lock (_sync)
        {
            if (!_plugins.TryGetValue(pluginId, out entry))
            {
                return Task.FromResult(FailureInfo(pluginId, "PLG-2001 未发现插件"));
            }
        }

        var rolled = UnloadEntry(entry, keepDisabled: false);
        Log(LogLevel.Info, LogEvents.PluginLoadUnload, $"插件已卸载：{pluginId}（回滚 {rolled} 个扩展点）");
        return Task.FromResult(entry.Info);
    }

    /// <inheritdoc />
    public async Task<PluginInfo> ReloadAsync(string pluginId, CancellationToken ct = default)
    {
        await UnloadAsync(pluginId, ct).ConfigureAwait(false);
        return await LoadAsync(pluginId, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<PluginInfo> GrantPermissionsAsync(string pluginId, PluginPermissions permissions, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(permissions);
        Entry? entry;
        lock (_sync)
        {
            if (!_plugins.TryGetValue(pluginId, out entry))
            {
                return Task.FromResult(FailureInfo(pluginId, "PLG-2001 未发现插件"));
            }

            _grants[pluginId] = permissions;
        }

        SaveGrants();
        Log(
            LogLevel.Info,
            LogEvents.PluginPermissionAudit,
            $"插件权限已{(permissions.IsEmpty ? "撤销" : "授予")}：{pluginId}（{string.Join(", ", permissions.GrantedNames())}）");

        var manifest = entry.Manifest;
        if (manifest is null)
        {
            return Task.FromResult(entry.Info);
        }

        var required = manifest.Permissions ?? PluginPermissions.None;
        if (!permissions.Covers(required))
        {
            var grantedNames = permissions.GrantedNames();
            var missing = required.GrantedNames()
                .Where(n => !grantedNames.Contains(n, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            var pendingError = $"等待授权权限：{string.Join(", ", missing)}";
            if (entry.Info.State is PluginState.Loaded)
            {
                UnloadEntry(entry, keepDisabled: false);
                lock (_sync)
                {
                    entry.Info = entry.Info with { State = PluginState.PendingPermission, LastError = pendingError };
                }
            }
            else if (entry.Info.State is PluginState.Discovered or PluginState.Unloaded or PluginState.PendingPermission)
            {
                lock (_sync)
                {
                    entry.Info = entry.Info with { State = PluginState.PendingPermission, LastError = pendingError };
                }
            }
        }
        else if (entry.Info.State is PluginState.PendingPermission)
        {
            lock (_sync)
            {
                entry.Info = entry.Info with { State = PluginState.Discovered, LastError = null };
            }
        }

        return Task.FromResult(entry.Info);
    }

    /// <inheritdoc />
    public Task<PluginInfo> SetEnabledAsync(string pluginId, bool enabled, CancellationToken ct = default)
    {
        Entry? entry;
        lock (_sync)
        {
            if (!_plugins.TryGetValue(pluginId, out entry))
            {
                return Task.FromResult(FailureInfo(pluginId, "PLG-2001 未发现插件"));
            }
        }

        if (!enabled)
        {
            if (entry.Info.State is PluginState.Loaded)
            {
                UnloadEntry(entry, keepDisabled: true);
            }

            lock (_sync)
            {
                entry.Info = entry.Info with { State = PluginState.Disabled, LastError = null };
            }

            Log(LogLevel.Info, LogEvents.PluginLoadUnload, $"插件已禁用：{pluginId}");
            return Task.FromResult(entry.Info);
        }

        lock (_sync)
        {
            if (entry.Info.State is PluginState.Disabled)
            {
                var required = entry.Manifest?.Permissions ?? PluginPermissions.None;
                var granted = _grants.GetValueOrDefault(pluginId) ?? PluginPermissions.None;
                entry.Info = granted.Covers(required)
                    ? entry.Info with { State = PluginState.Discovered, LastError = null }
                    : entry.Info with
                    {
                        State = PluginState.PendingPermission,
                        LastError = $"等待授权权限：{string.Join(", ", required.GrantedNames())}",
                    };
            }
        }

        Log(LogLevel.Info, LogEvents.PluginLoadUnload, $"插件已启用：{pluginId}");
        return Task.FromResult(entry.Info);
    }

    /// <inheritdoc />
    public void ReportFailure(string pluginId)
    {
        Entry? entry;
        int failures;
        lock (_sync)
        {
            if (!_plugins.TryGetValue(pluginId, out entry))
            {
                return;
            }

            entry.Failures++;
            failures = entry.Failures;
            entry.Info = entry.Info with { FailureCount = failures };
        }

        if (failures < _crashDisableThreshold)
        {
            return;
        }

        var rolled = entry.Info.State is PluginState.Loaded ? UnloadEntry(entry, keepDisabled: true) : 0;
        lock (_sync)
        {
            entry.Info = entry.Info with
            {
                State = PluginState.Disabled,
                FailureCount = failures,
                LastError = $"PLG-2002 连续失败 {failures} 次，已自动禁用",
            };
        }

        Log(LogLevel.Warn, LogEvents.PluginAutoDisabled, $"插件连续失败已自动禁用：{pluginId} 累计 {failures} 次（回滚 {rolled} 个扩展点）");
    }

    private async Task<PluginInfo> AwaitAndCleanupAsync(string pluginId, Lazy<Task<PluginInfo>> lazy, CancellationToken ct)
    {
        try
        {
            return await lazy.Value.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            if (lazy.IsValueCreated && lazy.Value.IsCompleted)
            {
                _loading.TryRemove(new KeyValuePair<string, Lazy<Task<PluginInfo>>>(pluginId, lazy));
            }
        }
    }

    private async Task<PluginInfo> LoadCoreAsync(string pluginId, CancellationToken ct)
    {
        Entry? entry;
        PluginState state;
        lock (_sync)
        {
            if (!_plugins.TryGetValue(pluginId, out entry))
            {
                return FailureInfo(pluginId, "PLG-2001 未发现插件");
            }

            state = entry.Info.State;
        }

        if (state is PluginState.Loaded or PluginState.Incompatible or PluginState.Failed)
        {
            return entry.Info;
        }

        if (state is PluginState.PendingPermission)
        {
            lock (_sync)
            {
                entry.Info = entry.Info with { LastError = "PLG-2001 等待权限授权，拒绝加载" };
            }

            return entry.Info;
        }

        if (state is PluginState.Disabled)
        {
            lock (_sync)
            {
                entry.Info = entry.Info with { LastError = "PLG-2001 插件已禁用" };
            }

            return entry.Info;
        }

        var manifest = entry.Manifest;
        if (manifest is null)
        {
            return entry.Info;
        }

        var registration = new PluginRegistration(
            pluginId,
            message => Log(LogLevel.Warn, LogEvents.PluginRegistrationRollback, $"插件回滚失败：{pluginId} {message}"));
        PluginLoadContext? context = null;
        IPluginEntry? instance = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            switch (manifest.Kind)
            {
                case PluginKind.Declarative:
                    await new DeclarativePluginLoader(entry.Folder).LoadAsync(registration, ct).ConfigureAwait(false);
                    break;
                case PluginKind.DotNet:
                    var entryPath = Path.Combine(entry.Folder, manifest.EntryAssembly!);
                    if (!File.Exists(entryPath))
                    {
                        throw new InvalidOperationException($"PLG-2001 入口程序集不存在：{manifest.EntryAssembly}");
                    }

                    context = new PluginLoadContext(entry.Folder, entryPath);
                    var assembly = context.LoadFromAssemblyPath(entryPath);
                    instance = CreateEntry(assembly);
                    instance.Register(registration);
                    break;
                default:
                    throw new InvalidOperationException($"PLG-2001 插件形态 {manifest.Kind} 装载器未实现");
            }

            lock (_sync)
            {
                entry.Registration = registration;
                entry.Context = context;
                entry.Instance = instance;
                entry.Info = entry.Info with { State = PluginState.Loaded, LastError = null };
            }

            Log(LogLevel.Info, LogEvents.PluginLoadUnload, $"插件已加载：{pluginId}（{manifest.Kind}，{registration.Count} 个扩展点）");
            return entry.Info;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var rolled = registration.Rollback();
            if (instance is IDisposable disposable)
            {
                try
                {
                    disposable.Dispose();
                }
                catch (Exception disposeError)
                {
                    Log(LogLevel.Warn, LogEvents.PluginRegistrationRollback, $"插件卸载回调失败：{pluginId} {disposeError.Message}");
                }
            }

            if (context is not null)
            {
                try
                {
                    context.Unload();
                }
                catch (InvalidOperationException)
                {
                    // 上下文已卸载或仍被引用；可卸载 ALC 交由 GC 回收。
                }
            }

            var message = ex.Message.StartsWith("PLG-2001", StringComparison.Ordinal)
                ? ex.Message
                : $"PLG-2001 插件加载失败：{ex.Message}";
            lock (_sync)
            {
                entry.Failures++;
                entry.Registration = null;
                entry.Context = null;
                entry.Instance = null;
                entry.Info = entry.Info with { State = PluginState.Failed, FailureCount = entry.Failures, LastError = message };
            }

            Log(LogLevel.Warn, LogEvents.PluginLoadFailed, $"插件加载失败：{pluginId} {message}（回滚 {rolled} 个扩展点）");
            return entry.Info;
        }
    }

    private int UnloadEntry(Entry entry, bool keepDisabled)
    {
        PluginRegistration? registration;
        PluginLoadContext? context;
        IPluginEntry? instance;
        lock (_sync)
        {
            if (entry.Registration is null && entry.Context is null && entry.Instance is null)
            {
                return 0;
            }

            registration = entry.Registration;
            context = entry.Context;
            instance = entry.Instance;
            entry.Registration = null;
            entry.Context = null;
            entry.Instance = null;
        }

        var rolled = registration?.Rollback() ?? 0;
        if (instance is IDisposable disposable)
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception ex)
            {
                Log(LogLevel.Warn, LogEvents.PluginRegistrationRollback, $"插件卸载回调失败：{entry.Info.Id} {ex.Message}");
            }
        }

        if (context is not null)
        {
            try
            {
                context.Unload();
            }
            catch (InvalidOperationException)
            {
                // 上下文已卸载；可卸载 ALC 交由 GC 回收。
            }
        }

        lock (_sync)
        {
            entry.Info = entry.Info with
            {
                State = keepDisabled ? PluginState.Disabled : PluginState.Unloaded,
                LastError = keepDisabled ? entry.Info.LastError : null,
            };
        }

        return rolled;
    }

    private PluginInfo Evaluate(Entry entry, IPluginManifest manifest)
    {
        if (Version.TryParse(manifest.MinHostVersion, out var minHost) && minHost > _hostVersion)
        {
            return ToInfo(manifest, PluginState.Incompatible, $"PLG-2001 宿主版本 {_hostVersion} 低于插件要求 {minHost}");
        }

        if (manifest.Kind is PluginKind.ProcessIsolated)
        {
            return ToInfo(manifest, PluginState.Failed, "PLG-2001 ProcessIsolated 装载器未实现，仅完成清单校验");
        }

        if (manifest.Kind is PluginKind.DotNet)
        {
            var entryPath = Path.Combine(entry.Folder, manifest.EntryAssembly!);
            if (!File.Exists(entryPath))
            {
                return ToInfo(manifest, PluginState.Failed, $"PLG-2001 入口程序集不存在：{manifest.EntryAssembly}");
            }
        }

        var required = manifest.Permissions ?? PluginPermissions.None;
        var granted = _grants.GetValueOrDefault(manifest.Id) ?? PluginPermissions.None;
        if (!granted.Covers(required))
        {
            var grantedNames = granted.GrantedNames();
            var missing = required.GrantedNames()
                .Where(n => !grantedNames.Contains(n, StringComparer.OrdinalIgnoreCase))
                .ToArray();
            return ToInfo(manifest, PluginState.PendingPermission, $"等待授权权限：{string.Join(", ", missing)}");
        }

        return ToInfo(manifest, PluginState.Discovered, null);
    }

    private static PluginInfo ToInfo(IPluginManifest manifest, PluginState state, string? error) =>
        new(manifest.Id, manifest.Name, manifest.Version, manifest.Kind, state, manifest.Capabilities,
            FailureCount: state is PluginState.Failed ? 1 : 0, LastError: error);

    private static IPluginEntry CreateEntry(Assembly assembly)
    {
        Type? type;
        try
        {
            type = assembly.GetTypes().FirstOrDefault(t =>
                t.IsClass
                && !t.IsAbstract
                && typeof(IPluginEntry).IsAssignableFrom(t)
                && t.GetConstructor(Type.EmptyTypes) is not null);
        }
        catch (ReflectionTypeLoadException ex)
        {
            throw new InvalidOperationException(
                $"PLG-2001 读取插件类型失败：{ex.LoaderExceptions.FirstOrDefault()?.Message ?? ex.Message}");
        }

        if (type is null)
        {
            throw new InvalidOperationException("PLG-2001 插件程序集未找到公开的 IPluginEntry 实现（需无参构造）");
        }

        return Activator.CreateInstance(type) as IPluginEntry
            ?? throw new InvalidOperationException("PLG-2001 插件入口实例化失败");
    }

    private static PluginInfo FailureInfo(string pluginId, string error) =>
        new(pluginId, pluginId, "0.0.0", PluginKind.Declarative, PluginState.Failed, [], FailureCount: 1, LastError: error);

    private Dictionary<string, PluginPermissions> LoadGrants()
    {
        var grants = new Dictionary<string, PluginPermissions>(StringComparer.Ordinal);
        try
        {
            if (!File.Exists(_grantsPath) || new FileInfo(_grantsPath).Length == 0)
            {
                return grants;
            }

            var bytes = File.ReadAllBytes(_grantsPath);
            var raw = JsonSerializer.Deserialize<Dictionary<string, List<string>>>(bytes);
            if (raw is null)
            {
                return grants;
            }

            foreach (var (id, names) in raw)
            {
                var permissions = PluginPermissions.FromNames(names, out _);
                if (permissions is not null)
                {
                    grants[id] = permissions;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            grants.Clear();
        }

        return grants;
    }

    private void SaveGrants()
    {
        try
        {
            var payload = _grants
                .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .ToDictionary(pair => pair.Key, pair => pair.Value.GrantedNames().ToList(), StringComparer.Ordinal);
            var directory = Path.GetDirectoryName(_grantsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.SerializeToUtf8Bytes(payload, GrantJsonOptions);
            var temp = _grantsPath + ".tmp";
            File.WriteAllBytes(temp, json);
            File.Move(temp, _grantsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log(LogLevel.Warn, LogEvents.PluginLoadFailed, $"PLG-2001 权限授权文件写入失败：{ex.Message}");
        }
    }

    private void Log(LogLevel level, string eventId, string message) => _log?.Log(level, eventId, message);

    private sealed class Entry
    {
        public required string Folder { get; init; }

        public required IPluginManifest? Manifest { get; init; }

        public PluginInfo Info { get; set; } = null!;

        public PluginRegistration? Registration { get; set; }

        public PluginLoadContext? Context { get; set; }

        public IPluginEntry? Instance { get; set; }

        public int Failures { get; set; }
    }
}

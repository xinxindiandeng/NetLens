namespace NetLens.Plugins.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Plugins;
using Xunit;

/// <summary>插件装载器（M15）：权限门控 / 授权持久化、声明式扩展点、进程内 ALC 加载与卸载回滚、失败禁用。</summary>
public sealed class PluginLoaderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "netlens-plugin-loader-" + Guid.NewGuid().ToString("N"));
    private readonly string _pluginsDir;
    private readonly ListLogSink _log = new();

    public PluginLoaderTests()
    {
        _pluginsDir = Path.Combine(_root, "plugins");
        Directory.CreateDirectory(_pluginsDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // 进程内插件程序集可能仍被可卸载 ALC 引用，临时目录留待系统清理。
        }
    }

    [Fact]
    public void Manifest_ParsesPermissionsAndQuota_AndRejectsInvalidValues()
    {
        var loader = new PluginManifestLoader();
        var manifest = loader.Parse("""
            { "id": "acme.perm", "name": "权限插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative", "capabilities": ["knowledge-pack"],
              "permissions": { "readPackets": true, "writeNotes": true, "networkAccess": false },
              "quota": { "maxMemoryBytes": 1048576, "maxCpuMsPerPacket": 3, "maxAsyncConcurrency": 4 } }
            """u8, out var error);

        Assert.NotNull(manifest);
        Assert.Null(error);
        Assert.NotNull(manifest!.Permissions);
        Assert.True(manifest.Permissions!.ReadPackets);
        Assert.True(manifest.Permissions.WriteNotes);
        Assert.False(manifest.Permissions.NetworkAccess);
        Assert.Equal(["readPackets", "writeNotes"], manifest.Permissions.GrantedNames());
        Assert.Equal(1048576, manifest.Quota!.MaxMemoryBytes);
        Assert.Equal(3, manifest.Quota.MaxCpuMsPerPacket);
        Assert.Equal(4, manifest.Quota.MaxAsyncConcurrency);
        Assert.Equal(PluginQuota.Default.MaxKvBytes, manifest.Quota.MaxKvBytes);

        var unknown = loader.Parse("""
            { "id": "acme.bad", "name": "x", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative", "permissions": { "readEverything": true } }
            """u8, out var unknownError);
        Assert.Null(unknown);
        Assert.Contains("未知权限名", unknownError, StringComparison.Ordinal);

        var nonBool = loader.Parse("""
            { "id": "acme.bad", "name": "x", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative", "permissions": { "readPackets": "yes" } }
            """u8, out var nonBoolError);
        Assert.Null(nonBool);
        Assert.Contains("布尔值", nonBoolError, StringComparison.Ordinal);

        var badQuota = loader.Parse("""
            { "id": "acme.bad", "name": "x", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative", "quota": { "maxAsyncConcurrency": 0 } }
            """u8, out var quotaError);
        Assert.Null(badQuota);
        Assert.Contains("配额无效", quotaError, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeclarativePlugin_LoadsRegistersExtensions_AndUnloadRollsBackLifo()
    {
        WriteManifest("acme.decl", """
            { "id": "acme.decl", "name": "声明式插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative", "capabilities": ["knowledge-pack", "analysis-rules"] }
            """);
        File.WriteAllText(Path.Combine(_pluginsDir, "acme.decl", "knowledge.json"), """
            [ { "id": "kb.tcp" }, { "id": "kb.http" } ]
            """);
        File.WriteAllText(Path.Combine(_pluginsDir, "acme.decl", "analysis-rules.json"), """
            { "rules": [ { "id": "rule.retrans" } ] }
            """);

        var manager = new PluginManager(_pluginsDir, log: _log);
        var discovered = await manager.DiscoverAsync(TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Discovered, Assert.Single(discovered).State);

        var loaded = await manager.LoadAsync("acme.decl", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Loaded, loaded.State);
        Assert.Null(loaded.LastError);
        var extensions = manager.Extensions("acme.decl");
        Assert.Equal(3, extensions.Count);
        Assert.Contains(extensions, e => e.ExtensionPoint == "knowledge-pack" && e.Key == "kb.tcp");
        Assert.Contains(extensions, e => e.ExtensionPoint == "knowledge-pack" && e.Key == "kb.http");
        Assert.Contains(extensions, e => e.ExtensionPoint == "packet-analyzer" && e.Key == "rule.retrans");
        Assert.Contains(_log.Entries, e => e.EventId == LogEvents.PluginLoadUnload && e.Message.Contains("已加载", StringComparison.Ordinal));

        var unloaded = await manager.UnloadAsync("acme.decl", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Unloaded, unloaded.State);
        Assert.Empty(manager.Extensions("acme.decl"));
        Assert.Contains(_log.Entries, e => e.EventId == LogEvents.PluginLoadUnload && e.Message.Contains("已卸载", StringComparison.Ordinal));

        var reloaded = await manager.ReloadAsync("acme.decl", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Loaded, reloaded.State);
        Assert.Equal(3, manager.Extensions("acme.decl").Count);
    }

    [Fact]
    public async Task DeclarativePlugin_InvalidJson_FailsWithPlg2001_AndNoExtensions()
    {
        WriteManifest("acme.badjson", """
            { "id": "acme.badjson", "name": "坏文件插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative" }
            """);
        File.WriteAllText(Path.Combine(_pluginsDir, "acme.badjson", "knowledge.json"), "{ not json");

        var manager = new PluginManager(_pluginsDir, log: _log);
        await manager.DiscoverAsync(TestContext.Current.CancellationToken);
        var loaded = await manager.LoadAsync("acme.badjson", TestContext.Current.CancellationToken);

        Assert.Equal(PluginState.Failed, loaded.State);
        Assert.Contains("PLG-2001", loaded.LastError, StringComparison.Ordinal);
        Assert.Contains("JSON 无效", loaded.LastError, StringComparison.Ordinal);
        Assert.Empty(manager.Extensions());
        Assert.Contains(_log.Entries, e => e.EventId == LogEvents.PluginLoadFailed);
    }

    [Fact]
    public async Task PermissionGatedPlugin_RequiresGrant_PersistsAndRevokes()
    {
        WriteManifest("acme.perm", """
            { "id": "acme.perm", "name": "需授权插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative", "capabilities": ["knowledge-pack"],
              "permissions": { "readPackets": true, "writeNotes": true } }
            """);
        File.WriteAllText(Path.Combine(_pluginsDir, "acme.perm", "knowledge.json"), """[ { "id": "kb.perm" } ]""");

        var manager = new PluginManager(_pluginsDir, log: _log);
        var info = Assert.Single(await manager.DiscoverAsync(TestContext.Current.CancellationToken));
        Assert.Equal(PluginState.PendingPermission, info.State);
        Assert.Contains("等待授权权限", info.LastError, StringComparison.Ordinal);
        Assert.Contains("readPackets", info.LastError, StringComparison.Ordinal);

        var blocked = await manager.LoadAsync("acme.perm", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.PendingPermission, blocked.State);
        Assert.Contains("拒绝加载", blocked.LastError, StringComparison.Ordinal);

        var partial = await manager.GrantPermissionsAsync(
            "acme.perm",
            new PluginPermissions(ReadPackets: true),
            TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.PendingPermission, partial.State);
        Assert.Contains("writeNotes", partial.LastError, StringComparison.Ordinal);

        var granted = await manager.GrantPermissionsAsync(
            "acme.perm",
            new PluginPermissions(ReadPackets: true, WriteNotes: true),
            TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Discovered, granted.State);
        Assert.Null(granted.LastError);
        Assert.Contains(_log.Entries, e => e.EventId == LogEvents.PluginPermissionAudit);
        Assert.True(File.Exists(manager.GrantsPath));

        var loaded = await manager.LoadAsync("acme.perm", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Loaded, loaded.State);

        var reloadedManager = new PluginManager(_pluginsDir, log: _log);
        var rediscovered = Assert.Single(await reloadedManager.DiscoverAsync(TestContext.Current.CancellationToken));
        Assert.Equal(PluginState.Discovered, rediscovered.State);
        Assert.Equal(["readPackets", "writeNotes"], reloadedManager.GrantedPermissions("acme.perm").GrantedNames());

        var revoked = await manager.GrantPermissionsAsync("acme.perm", PluginPermissions.None, TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.PendingPermission, revoked.State);
        Assert.Empty(manager.Extensions("acme.perm"));
    }

    [Fact]
    public async Task DotNetPlugin_LoadsInCollectibleContext_RegistersAndUnloads()
    {
        var assemblyFile = Path.GetFileName(typeof(PluginLoaderTests).Assembly.Location);
        WriteManifest("acme.code", $$"""
            { "id": "acme.code", "name": "进程内插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "DotNet", "entryAssembly": "{{assemblyFile}}", "capabilities": ["packet-format"] }
            """);
        File.Copy(typeof(PluginLoaderTests).Assembly.Location, Path.Combine(_pluginsDir, "acme.code", assemblyFile));

        var manager = new PluginManager(_pluginsDir, log: _log);
        var info = Assert.Single(await manager.DiscoverAsync(TestContext.Current.CancellationToken));
        Assert.Equal(PluginState.Discovered, info.State);

        var loaded = await manager.LoadAsync("acme.code", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Loaded, loaded.State);
        var extension = Assert.Single(manager.Extensions("acme.code"));
        Assert.Equal("packet-format", extension.ExtensionPoint);
        Assert.Equal("acme.code/format", extension.Key);

        var unloaded = await manager.UnloadAsync("acme.code", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Unloaded, unloaded.State);
        Assert.Empty(manager.Extensions());
    }

    [Fact]
    public async Task DotNetPlugin_WithoutEntryType_FailsWithPlg2001()
    {
        var kernelFile = Path.GetFileName(typeof(IPluginHost).Assembly.Location);
        WriteManifest("acme.empty", $$"""
            { "id": "acme.empty", "name": "无入口插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "DotNet", "entryAssembly": "{{kernelFile}}" }
            """);
        File.Copy(typeof(IPluginHost).Assembly.Location, Path.Combine(_pluginsDir, "acme.empty", kernelFile));

        var manager = new PluginManager(_pluginsDir, log: _log);
        await manager.DiscoverAsync(TestContext.Current.CancellationToken);
        var loaded = await manager.LoadAsync("acme.empty", TestContext.Current.CancellationToken);

        Assert.Equal(PluginState.Failed, loaded.State);
        Assert.Contains("PLG-2001", loaded.LastError, StringComparison.Ordinal);
        Assert.Contains("IPluginEntry", loaded.LastError, StringComparison.Ordinal);
        Assert.Empty(manager.Extensions());
    }

    [Fact]
    public async Task ReportFailure_DisablesAfterThreshold_AndSetEnabledReenables()
    {
        WriteManifest("acme.flaky", """
            { "id": "acme.flaky", "name": "不稳定插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative" }
            """);
        File.WriteAllText(Path.Combine(_pluginsDir, "acme.flaky", "knowledge.json"), """[ { "id": "kb.flaky" } ]""");

        var manager = new PluginManager(_pluginsDir, log: _log);
        await manager.DiscoverAsync(TestContext.Current.CancellationToken);
        await manager.LoadAsync("acme.flaky", TestContext.Current.CancellationToken);

        manager.ReportFailure("acme.flaky");
        manager.ReportFailure("acme.flaky");
        Assert.Equal(PluginState.Loaded, Assert.Single(manager.List()).State);

        manager.ReportFailure("acme.flaky");
        var disabled = Assert.Single(manager.List());
        Assert.Equal(PluginState.Disabled, disabled.State);
        Assert.Equal(3, disabled.FailureCount);
        Assert.Contains("PLG-2002", disabled.LastError, StringComparison.Ordinal);
        Assert.Empty(manager.Extensions());
        Assert.Contains(_log.Entries, e => e.EventId == LogEvents.PluginAutoDisabled);

        var enabled = await manager.SetEnabledAsync("acme.flaky", true, TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Discovered, enabled.State);
        Assert.Null(enabled.LastError);
        var reloaded = await manager.LoadAsync("acme.flaky", TestContext.Current.CancellationToken);
        Assert.Equal(PluginState.Loaded, reloaded.State);
    }

    [Fact]
    public async Task ConcurrentLoads_SingleFlight_RegisterExtensionsOnce()
    {
        WriteManifest("acme.single", """
            { "id": "acme.single", "name": "单飞插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "Declarative" }
            """);
        File.WriteAllText(Path.Combine(_pluginsDir, "acme.single", "knowledge.json"), """
            [ { "id": "kb.a" }, { "id": "kb.b" } ]
            """);

        var manager = new PluginManager(_pluginsDir, log: _log);
        await manager.DiscoverAsync(TestContext.Current.CancellationToken);
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => manager.LoadAsync("acme.single", TestContext.Current.CancellationToken)));

        Assert.All(results, r => Assert.Equal(PluginState.Loaded, r.State));
        Assert.Equal(2, manager.Extensions("acme.single").Count);
    }

    [Fact]
    public void Registration_RollbackIsLifo_AndContinuesAfterUndoFailure()
    {
        var order = new List<string>();
        var errors = new List<string>();
        var registration = new PluginRegistration("acme.reg", errors.Add);
        registration.Add("knowledge-pack", "a", () => order.Add("a"));
        registration.Add("knowledge-pack", "b", () => throw new InvalidOperationException("boom"));
        registration.Add("knowledge-pack", "c", () => order.Add("c"));
        Assert.Equal(3, registration.Count);

        var rolled = registration.Rollback();

        Assert.Equal(3, rolled);
        Assert.Equal(["c", "a"], order);
        Assert.Single(errors);
        Assert.Contains("b", errors[0], StringComparison.Ordinal);
        Assert.Empty(registration.Extensions);
    }

    private void WriteManifest(string folder, string json)
    {
        var directory = Path.Combine(_pluginsDir, folder);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "plugin.json"), json);
    }

    private sealed class ListLogSink : ILogSink
    {
        private readonly List<LogEntry> _entries = [];

        public IReadOnlyList<LogEntry> Entries
        {
            get
            {
                lock (_entries)
                {
                    return [.. _entries];
                }
            }
        }

        public LogLevel MinLevel => LogLevel.Trace;

        public void Write(in LogEntry entry)
        {
            lock (_entries)
            {
                _entries.Add(entry);
            }
        }

        public void Flush()
        {
        }
    }
}

/// <summary>测试用进程内插件入口（DotNet 形态，需公开无参构造）。</summary>
public sealed class TestEntryPlugin : IPluginEntry
{
    /// <inheritdoc />
    public void Register(IPluginRegistration registration) =>
        registration.Add("packet-format", "acme.code/format");
}

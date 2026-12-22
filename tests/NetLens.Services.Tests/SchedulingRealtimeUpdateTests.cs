namespace NetLens.Services.Tests;

using System.Security.Cryptography;
using System.Text;
using NetLens.Kernel.Boundary;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Diagnostics;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.Scheduling;
using NetLens.Modules.Realtime;
using NetLens.Modules.Update;
using NetLens.Services.Realtime;
using NetLens.Services.Scheduling;
using NetLens.Services.Update;
using Xunit;

/// <summary>第四批：调度/实时/更新模块实现与四个服务（RuntimeScheduler/Realtime/Update/HotSwap）的行为测试。</summary>
public sealed class SchedulingRealtimeUpdateTests
{
    [Fact]
    public async Task InMemoryRealtimeSessionStore_UpsertsQueriesAndSavesStreamStats()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRealtimeSessionStore();
        var now = DateTimeOffset.UtcNow;
        var first = Session(10, 7, now, []);
        var second = Session(11, 7, now, [Stream(0x1111, decrypted: false)]);
        var other = Session(12, 8, now, []);
        await store.UpsertAsync(first, ct);
        await store.UpsertAsync(second, ct);
        await store.UpsertAsync(other, ct);

        var listed = await store.QueryAsync(7, ct);
        Assert.Equal([10L, 11L], listed.Select(item => item.Id).ToArray());
        Assert.NotNull(await store.GetAsync(11, ct));
        Assert.Null(await store.GetAsync(999, ct));

        await store.SaveStreamStatsAsync(10, [Stream(0x2222, decrypted: true)], ct);
        var updated = await store.GetAsync(10, ct);
        Assert.NotNull(updated);
        Assert.Single(updated!.Streams);
        Assert.Equal(0x2222u, updated.Streams[0].Ssrc);

        await store.SaveStreamStatsAsync(999, [], ct);
    }

    [Fact]
    public async Task InMemorySrtpKeyProvider_ParsesNssKeyLog_AndManualImport()
    {
        var ct = TestContext.Current.CancellationToken;
        var provider = new InMemorySrtpKeyProvider();
        Assert.Equal(WebRtcKeySource.None, provider.ActiveSource);
        Assert.False(provider.HasKeyFor(4660));

        const string keyLog = """
            # NetLens test key log
            SRTP_MASTER 4660 AAECAwQFBgcICQoLDA0ODw== EBESExQVFhcYGRobHB0eHw== AES_CM_128_HMAC_SHA1_80
            SRTP_MASTER * AAEBAgMEBQYHCAkKCwwNDg8= EBESExQVFhcYGRobHB0eHw==

            SRTP_MASTER not-ssrc AAECAwQFBgcICQoLDA0ODw== EBESExQVFhcYGRobHB0eHw==
            SRTP_MASTER 1 not-base64 EBESExQVFhcYGRobHB0eHw==
            """;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(keyLog));
        var loaded = await provider.LoadNssKeyLogAsync(stream, ct);
        Assert.Equal(2, loaded);
        Assert.Equal(WebRtcKeySource.NssKeyLog, provider.ActiveSource);
        Assert.True(provider.HasKeyFor(4660));
        Assert.True(provider.HasKeyFor(123456));
        Assert.False(provider.TryGetKeys(4660, out _));

        var invalid = await Assert.ThrowsAsync<NetLensException>(async () =>
            await provider.AddManualAsync(Material(1, "not-base64", "EBESExQVFhcYGRobHB0eHw=="), ct));
        Assert.Equal("rtc.invalid_key_material", invalid.Code);
        await provider.AddManualAsync(Material(9, "AAECAwQFBgcICQoLDA0ODw==", "EBESExQVFhcYGRobHB0eHw=="), ct);
        Assert.True(provider.HasKeyFor(9));

        provider.Clear();
        Assert.Equal(WebRtcKeySource.None, provider.ActiveSource);
        Assert.False(provider.HasKeyFor(9));
        Assert.False(provider.HasKeyFor(123456));
    }

    [Fact]
    public async Task RealtimeService_QueriesSessions_ForwardsDomainEvents_AndManagesKeys()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryRealtimeSessionStore();
        var provider = new InMemorySrtpKeyProvider();
        var bus = new TypedEventBus();
        using var service = new RealtimeService(provider, store, bus);
        var now = DateTimeOffset.UtcNow;
        var session = Session(100, 7, now, [Stream(0xCAFE, decrypted: false)]);
        await store.UpsertAsync(session, ct);

        Assert.Equal(WebRtcKeySource.None, service.KeySource);
        var invalid = await Assert.ThrowsAsync<NetLensException>(async () =>
            await service.ListSessionsAsync(0, ct));
        Assert.Equal("rtc.invalid_session", invalid.Code);
        await Assert.ThrowsAsync<NetLensException>(async () =>
            await service.GetSessionAsync(0, ct));

        var listed = await service.ListSessionsAsync(7, ct);
        Assert.Single(listed);
        var streams = await service.GetStreamStatsAsync(100, ct);
        Assert.Single(streams);
        Assert.False(streams[0].IsDecrypted);
        Assert.Empty(await service.GetStreamStatsAsync(999, ct));
        Assert.Null(await service.GetSessionAsync(999, ct));

        WebRtcSessionUpdatedEvent? forwarded = null;
        service.SessionUpdated += evt => forwarded = evt;
        await bus.PublishAsync(new WebRtcSessionUpdatedEvent(7, session, now), ct);
        Assert.NotNull(forwarded);
        Assert.Equal(100, forwarded!.Session.Id);

        var missingResult = await service.LoadNssKeyLogFileAsync(Path.Combine(Path.GetTempPath(), "netlens-missing-keylog-" + Guid.NewGuid().ToString("N")), ct);
        Assert.Equal(0, missingResult.Loaded);
        Assert.NotEmpty(missingResult.Warnings);
        var emptyPath = await service.LoadNssKeyLogFileAsync(" ", ct);
        Assert.Equal(0, emptyPath.Loaded);
        Assert.NotEmpty(emptyPath.Warnings);

        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var keyLogPath = Path.Combine(root, "keys.log");
            await File.WriteAllTextAsync(
                keyLogPath,
                "SRTP_MASTER 4660 AAECAwQFBgcICQoLDA0ODw== EBESExQVFhcYGRobHB0eHw==\n",
                ct);
            var loaded = await service.LoadNssKeyLogFileAsync(keyLogPath, ct);
            Assert.Equal(1, loaded.Loaded);
            Assert.Empty(loaded.Warnings);
            Assert.Equal(WebRtcKeySource.NssKeyLog, service.KeySource);
        }
        finally
        {
            TryDelete(root);
        }

        var invalidMaterial = await service.ImportKeyMaterialAsync(Material(2, "not-base64", "EBESExQVFhcYGRobHB0eHw=="), ct);
        Assert.Equal(0, invalidMaterial.Loaded);
        Assert.Equal(1, invalidMaterial.Skipped);
        Assert.NotEmpty(invalidMaterial.Warnings);
        var imported = await service.ImportKeyMaterialAsync(Material(2, "AAECAwQFBgcICQoLDA0ODw==", "EBESExQVFhcYGRobHB0eHw=="), ct);
        Assert.Equal(1, imported.Loaded);
        Assert.Equal(WebRtcKeySource.ManualImported, service.KeySource);

        await service.ClearKeysAsync(ct);
        Assert.Equal(WebRtcKeySource.None, service.KeySource);
        Assert.False(provider.HasKeyFor(4660));
    }

    [Fact]
    public void SemanticVersionComparer_RejectsByVersionChannelPrereleasePinAndSkip()
    {
        var comparer = new SemanticVersionComparer();
        var current = V("0.1.0");
        var stable = Release("0.2.0", prerelease: false, channel: ReleaseChannel.Stable);
        Assert.True(comparer.IsAcceptable(stable, new UpdateSettings { Channel = ReleaseChannel.Beta }, current));
        Assert.False(comparer.IsAcceptable(stable, new UpdateSettings { Channel = ReleaseChannel.Beta, PinnedVersion = "0.3.0" }, current));
        Assert.False(comparer.IsAcceptable(stable, new UpdateSettings { Channel = ReleaseChannel.Beta, SkippedVersion = "0.2.0" }, current));
        Assert.True(comparer.IsAcceptable(stable, new UpdateSettings { Channel = ReleaseChannel.Beta, PinnedVersion = "0.2.0" }, current));
        Assert.True(comparer.IsAcceptable(stable, new UpdateSettings(), current));
        Assert.False(comparer.IsAcceptable(Release("0.2.0", channel: ReleaseChannel.Beta), new UpdateSettings(), current));
        Assert.False(comparer.IsAcceptable(Release("0.1.0", prerelease: false, channel: ReleaseChannel.Stable), new UpdateSettings { Channel = ReleaseChannel.Beta }, current));

        var betaPrerelease = Release("0.3.0", prerelease: true, channel: ReleaseChannel.Beta);
        Assert.False(comparer.IsAcceptable(betaPrerelease, new UpdateSettings { Channel = ReleaseChannel.Stable }, current));
        Assert.True(comparer.IsAcceptable(betaPrerelease, new UpdateSettings { Channel = ReleaseChannel.Beta }, current));
        Assert.True(comparer.Compare(V("0.2.0"), V("0.1.0")) > 0);
    }

    [Fact]
    public void BasicUpdatePlanner_ComputesAssetsComponentsAndHotSwapEligibility()
    {
        var planner = new BasicUpdatePlanner();
        var settings = new UpdateSettings();
        var env = Env();
        var now = DateTimeOffset.UtcNow;
        var core = Component("core", "Core", UpdateComponentKind.Core, UpdateApplyMode.Overwrite, HotSwapMode.None, 100);
        var plugin = Component("plugin", "Plugin", UpdateComponentKind.Plugin, UpdateApplyMode.HotSwap, HotSwapMode.CollectibleModule, 200);
        var manifest = new UpdateManifest(
            "1.0",
            V("0.2.0"),
            V("0.1.0"),
            ReleaseChannel.Stable,
            now,
            [core, plugin],
            [new UpdateFileEntry("bin/app.dll", 10, "abc", "core", UpdateFileAction.Replace)]);
        var release = new ReleaseInfo(
            "v0.2.0",
            V("0.2.0"),
            ReleaseChannel.Stable,
            false,
            "Release",
            "notes",
            now,
            "https://example.test/r",
            [
                new UpdateAsset("netlens.zip", "https://example.test/netlens.zip", 500, null, UpdateAssetKind.Package),
                new UpdateAsset("netlens.delta", "https://example.test/netlens.delta", 50, null, UpdateAssetKind.Delta),
            ],
            manifest);

        var partial = planner.CreatePlan(
            release,
            env,
            settings,
            new UpdateApplyOptions(UpdateApplyMode.Partial, ComponentIds: ["core"]));
        Assert.Single(partial.Components);
        Assert.Equal(550, partial.DownloadBytes);
        Assert.Equal(560, partial.RequiredDiskBytes);
        Assert.False(partial.RequiresRestart);
        Assert.False(partial.CanHotSwap);

        var hotSwap = planner.CreatePlan(release, env, settings, new UpdateApplyOptions(UpdateApplyMode.HotSwap, ComponentIds: ["plugin"]));
        Assert.Single(hotSwap.Components);
        Assert.True(hotSwap.CanHotSwap);
        Assert.False(hotSwap.RequiresRestart);

        var hotSwapMixed = planner.CreatePlan(release, env, settings, new UpdateApplyOptions(UpdateApplyMode.HotSwap));
        Assert.Equal(2, hotSwapMixed.Components.Count);
        Assert.False(hotSwapMixed.CanHotSwap);

        var overwrite = planner.CreatePlan(
            new ReleaseInfo("v0.2.0", V("0.2.0"), ReleaseChannel.Stable, false, "R", "n", now, "u", [], null),
            env,
            settings,
            new UpdateApplyOptions(UpdateApplyMode.Overwrite));
        Assert.True(overwrite.RequiresRestart);
        Assert.NotEmpty(overwrite.Warnings);
        Assert.Same(overwrite, planner.Replan(overwrite, env));
    }

    [Fact]
    public void EnvironmentUpdateSafetyEvaluator_BlocksOverwriteAndWarnsForHotSwap()
    {
        var evaluator = new EnvironmentUpdateSafetyEvaluator();
        var settings = new UpdateSettings();
        var core = Component("core", "Core", UpdateComponentKind.Core, UpdateApplyMode.Overwrite, HotSwapMode.None, 10);
        var manifest = new UpdateManifest("1.0", V("0.2.0"), V("0.1.0"), ReleaseChannel.Stable, DateTimeOffset.UtcNow, [core], []);
        var release = new ReleaseInfo("v0.2.0", V("0.2.0"), ReleaseChannel.Stable, false, "R", "n", DateTimeOffset.UtcNow, "u", [], manifest);
        var planner = new BasicUpdatePlanner();
        var overwritePlan = planner.CreatePlan(release, Env(), settings, new UpdateApplyOptions(UpdateApplyMode.Overwrite));
        var busyEnv = new UpdateEnvironmentSnapshot(
            IsCapturing: true,
            IsProxyRunning: true,
            HasPausedBreakpoints: true,
            HasPendingIntercepts: true,
            ActiveExports: 1,
            ActiveSessions: 2,
            FreeDiskBytes: 0,
            IsMeteredNetwork: true,
            IsElevated: false,
            LoadedModules: []);
        var blockers = evaluator.Evaluate(overwritePlan, busyEnv, settings);
        Assert.Contains(blockers, item => item.Code == "update.capture_active" && item.Severity == UpdateBlockerSeverity.Blocker);
        Assert.Contains(blockers, item => item.Code == "update.proxy_active");
        Assert.Contains(blockers, item => item.Code == "update.breakpoint_paused");
        Assert.Contains(blockers, item => item.Code == "update.intercept_pending");
        Assert.Contains(blockers, item => item.Code == "update.export_active");
        Assert.Contains(blockers, item => item.Code == "update.disk_insufficient");
        Assert.Contains(blockers, item => item.Code == "update.metered_network" && item.Severity == UpdateBlockerSeverity.Warning);

        var partialPlan = planner.CreatePlan(release, Env(), settings, new UpdateApplyOptions(UpdateApplyMode.Partial));
        var hotEnv = new UpdateEnvironmentSnapshot(false, false, true, false, 0, 2, long.MaxValue, false, false, []);
        var hotBlockers = evaluator.Evaluate(partialPlan, hotEnv, settings);
        var single = Assert.Single(hotBlockers);
        Assert.Equal("update.hotswap_breakpoint_active", single.Code);
        Assert.Equal(UpdateBlockerSeverity.Warning, single.Severity);
    }

    [Fact]
    public async Task FileUpdateStateStore_RoundTripsStateSettingsAndHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileUpdateStateStore(Path.Combine(root, "updates"));
            var initial = await store.LoadAsync(ct);
            Assert.Equal(V("0.1.0"), initial.CurrentVersion);
            Assert.Empty(initial.History);
            Assert.Equal(TimeSpan.FromHours(24), (await store.LoadSettingsAsync(ct)).CheckInterval);

            await store.SaveAsync(initial with { CurrentVersion = V("0.2.0"), Stage = UpdateStage.Completed }, ct);
            await store.AppendHistoryAsync(
                new UpdateHistoryEntry(Guid.NewGuid(), V("0.1.0"), V("0.2.0"), UpdateApplyMode.Partial, UpdateStage.Completed, DateTimeOffset.UtcNow, false, null),
                ct);
            await store.SaveSettingsAsync(new UpdateSettings { Channel = ReleaseChannel.Beta, SkippedVersion = "0.2.0" }, ct);

            var reloadedStore = new FileUpdateStateStore(Path.Combine(root, "updates"));
            var state = await reloadedStore.LoadAsync(ct);
            Assert.Equal(V("0.2.0"), state.CurrentVersion);
            Assert.Equal(UpdateStage.Completed, state.Stage);
            Assert.Single(state.History);
            var settings = await reloadedStore.LoadSettingsAsync(ct);
            Assert.Equal(ReleaseChannel.Beta, settings.Channel);
            Assert.Equal("0.2.0", settings.SkippedVersion);
            Assert.NotNull(await reloadedStore.RecoverAsync(ct));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task FileInstalledManifestStore_PersistsAndResolvesHashesCaseInsensitively()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new FileInstalledManifestStore(Path.Combine(root, "updates"));
            var empty = await store.LoadAsync(ct);
            Assert.Empty(empty.Files);
            var manifest = new InstalledManifest(
                1,
                V("0.2.0"),
                [new InstalledComponent("core", V("0.2.0"), UpdateComponentKind.Core, UpdateApplyMode.Partial, HotSwapMode.None)],
                [new InstalledFile("bin/app.dll", 3, "abc123")],
                DateTimeOffset.UtcNow);
            await store.SaveAsync(manifest, ct);
            Assert.True(store.TryGetFileHash("\\BIN\\app.dll", out var hash));
            Assert.Equal("abc123", hash);
            Assert.False(store.TryGetFileHash("bin/other.dll", out _));
            Assert.False(store.TryGetFileHash(" ", out _));

            var reloaded = await new FileInstalledManifestStore(Path.Combine(root, "updates")).LoadAsync(ct);
            Assert.Equal(V("0.2.0"), reloaded.Version);
            Assert.Single(reloaded.Files);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task FileUpdateDownloader_VerifiesFileSizeAndHash()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var path = Path.Combine(root, "payload.bin");
            var bytes = Encoding.UTF8.GetBytes("netlens");
            await File.WriteAllBytesAsync(path, bytes, ct);
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var downloader = new FileUpdateDownloader();
            Assert.True(await downloader.VerifyFileAsync(path, new UpdateFileEntry("payload.bin", bytes.Length, hash, null, UpdateFileAction.Add), ct));
            Assert.False(await downloader.VerifyFileAsync(path, new UpdateFileEntry("payload.bin", bytes.Length + 1, hash, null, UpdateFileAction.Add), ct));
            Assert.False(await downloader.VerifyFileAsync(path, new UpdateFileEntry("payload.bin", bytes.Length, new string('0', 64), null, UpdateFileAction.Add), ct));
            Assert.False(await downloader.VerifyFileAsync(Path.Combine(root, "missing.bin"), new UpdateFileEntry("missing.bin", 0, hash, null, UpdateFileAction.Add), ct));
            var ex = await Assert.ThrowsAsync<NetLensException>(async () =>
                await downloader.DownloadAsync(new UpdateAsset("pkg", "https://example.test/pkg", 1, null, UpdateAssetKind.Package), path, new UpdateDownloadOptions(), null, ct));
            Assert.Equal("update.downloader_unsupported", ex.Code);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task FileUpdateManifestVerifier_VerifiesFilesAndRejectsTraversal()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var content = Encoding.UTF8.GetBytes("hello");
            await File.WriteAllBytesAsync(Path.Combine(root, "ok.txt"), content, ct);
            var hash = Convert.ToHexStringLower(SHA256.HashData(content));
            var verifier = new FileUpdateManifestVerifier();
            var good = new UpdateFileEntry("ok.txt", content.Length, hash, null, UpdateFileAction.Add);
            var escape = new UpdateFileEntry("../escape.txt", 0, hash, null, UpdateFileAction.Add);
            var failed = await verifier.VerifyFilesAsync(root, [good, escape], ct);
            Assert.False(failed.IsSuccess);
            Assert.Equal("update.file_verification_failed", failed.Error?.Code);
            Assert.Contains("../escape.txt", failed.FailedFiles);
            Assert.DoesNotContain("ok.txt", failed.FailedFiles);

            var passed = await verifier.VerifyFilesAsync(root, [good], ct);
            Assert.True(passed.IsSuccess);
            Assert.Null(passed.Error);

            var manifest = new UpdateManifest("1.0", V("0.2.0"), V("0.1.0"), ReleaseChannel.Stable, DateTimeOffset.UtcNow, [], [good], "key-1");
            var signature = await verifier.VerifyManifestAsync(manifest, new byte[] { 1, 2, 3 }, ct);
            Assert.False(signature.IsSuccess);
            Assert.Equal("update.verifier_unsupported", signature.Error?.Code);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task InMemoryRollbackManager_RegistersPoints_ListsAndPrunes_WithoutFakingRollback()
    {
        var ct = TestContext.Current.CancellationToken;
        var manager = new InMemoryRollbackManager();
        var plan = PlanFor("0.2.0");
        var point = await manager.CreateAsync(plan, [], ct);
        Assert.Equal(V("0.2.0"), point.Version);
        Assert.Equal(["core"], point.ComponentIds);
        Assert.Single(await manager.ListAsync(ct));

        var unsupported = await manager.RollbackAsync(point.Id, ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal("update.rollback_unsupported", unsupported.Error?.Code);
        var missing = await manager.RollbackAsync(Guid.NewGuid(), ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal("update.rollback_point_not_found", missing.Error?.Code);

        Assert.Equal(1, await manager.PruneAsync(keep: 0, ct: ct));
        Assert.Empty(await manager.ListAsync(ct));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await manager.PruneAsync(keep: -1, ct: ct));
    }

    [Fact]
    public async Task RuntimeSchedulerService_AcquireModuleLease_RefCounts_IdleUnloads_AndWarmup()
    {
        var ct = TestContext.Current.CancellationToken;
        var options = new SchedulerOptions { MemoryBudgetMB = 1, WarmUnloadIdle = TimeSpan.FromMilliseconds(60) };
        using var scheduler = new WorkScheduler(options);
        var governor = new MemoryGovernor(options);
        using var processes = new ProcessSupervisor();
        var optional = new TestModule("optional-test", required: false, ModuleLoadTrigger.OnFeatureUse);
        var startup = new TestModule("startup-test", required: true, ModuleLoadTrigger.Startup);
        var registry = new InMemoryModuleRegistry([optional, startup]);
        var faults = new InMemoryFaultReporter();
        using var service = new RuntimeSchedulerService(scheduler, governor, processes, registry, faults, options: options);

        await service.WarmupAsync(ct);
        Assert.True(registry.IsLoaded("startup-test"));
        Assert.False(registry.IsLoaded("optional-test"));

        var first = await service.AcquireModuleAsync("optional-test", ModuleLoadReason.ServiceDemand, ct);
        var second = await service.AcquireModuleAsync("optional-test", ModuleLoadReason.ServiceDemand, ct);
        Assert.True(registry.IsLoaded("optional-test"));
        Assert.False(first.IsReleased);
        first.Dispose();
        Assert.True(first.IsReleased);
        await Task.Delay(TimeSpan.FromMilliseconds(220), ct);
        Assert.True(registry.IsLoaded("optional-test"));
        second.Dispose();
        await WaitUntilAsync(() => !registry.IsLoaded("optional-test"), TimeSpan.FromSeconds(3), ct);

        var trimCalls = 0;
        using var subscription = governor.SubscribeTrim((_, _, _) =>
        {
            Interlocked.Increment(ref trimCalls);
            return ValueTask.CompletedTask;
        });
        await service.RebalanceAsync(MemoryPressureLevel.Elevated, ct);
        Assert.Equal(Enum.GetValues<MemoryLeaseKind>().Length, Volatile.Read(ref trimCalls));
        await service.RequestTrimAsync(ct);
        Assert.Equal(Enum.GetValues<MemoryLeaseKind>().Length * 2, Volatile.Read(ref trimCalls));

        var snapshot = service.Snapshot();
        Assert.Equal(6, snapshot.Lanes.Count);
        Assert.Equal(0, snapshot.ProcessSlotsUsed);

        var missing = await Assert.ThrowsAsync<NetLensException>(async () =>
            await service.AcquireModuleAsync("missing-module", ModuleLoadReason.ServiceDemand, ct));
        Assert.Equal("sch.module_unavailable", missing.Code);
        Assert.NotEmpty(faults.Recent());

        await service.ShutdownAsync(TimeSpan.FromMilliseconds(200), ct);
        await service.ShutdownAsync(TimeSpan.FromMilliseconds(200), ct);
        var closed = await Assert.ThrowsAsync<NetLensException>(async () =>
            await service.AcquireModuleAsync("optional-test", ModuleLoadReason.ServiceDemand, ct));
        Assert.Equal("sch.shutting_down", closed.Code);
    }

    [Fact]
    public async Task UpdateService_CheckAsync_UnsupportedFeed_ReturnsUnavailable_AndCaches()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var scheduler = new WorkScheduler();
            using var service = CreateUpdateService(Path.Combine(root, "updates"), scheduler);
            var first = await service.CheckAsync(false, ct);
            Assert.False(first.IsUpdateAvailable);
            Assert.False(first.IsCached);
            Assert.Equal("unavailable", first.Source);
            Assert.Null(first.Latest);

            var cached = await service.CheckAsync(false, ct);
            Assert.True(cached.IsCached);
            Assert.Equal(first.CheckedAt, cached.CheckedAt);

            var forced = await service.CheckAsync(true, ct);
            Assert.False(forced.IsCached);
            Assert.NotNull((await service.GetStateAsync(ct)).LastCheckedAt);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task UpdateService_Plan_AndDownloadStage_ReportBlockersHonestly()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var scheduler = new WorkScheduler();
            using var service = CreateUpdateService(Path.Combine(root, "updates"), scheduler);

            var unavailable = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.PlanAsync(new UpdatePlanRequest(null), ct));
            Assert.Equal("update.release_unavailable", unavailable.Code);

            var partial = await service.PlanAsync(new UpdatePlanRequest(Release("0.2.0"), UpdateApplyMode.Partial), ct);
            Assert.False(partial.IsBlocked);
            Assert.Equal(UpdateApplyMode.Partial, partial.Mode);
            Assert.Equal(1024, partial.DownloadBytes);
            Assert.False(partial.RequiresRestart);
            Assert.False(partial.CanHotSwap);

            var hotSwap = await service.PlanAsync(new UpdatePlanRequest(Release("0.2.0", applyMode: UpdateApplyMode.HotSwap, hotSwap: HotSwapMode.CollectibleModule), UpdateApplyMode.HotSwap), ct);
            Assert.False(hotSwap.IsBlocked);
            Assert.True(hotSwap.CanHotSwap);

            var notNewer = await service.PlanAsync(new UpdatePlanRequest(Release("0.0.5")), ct);
            Assert.Contains(notNewer.Blockers, item => item.Code == "update.version_not_newer");
            var blocked = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.DownloadAndStageAsync(notNewer.PlanId, null, ct));
            Assert.Equal("update.plan_blocked", blocked.Code);

            var incompatible = await service.PlanAsync(new UpdatePlanRequest(Release("0.2.0", minHost: "9.0.0")), ct);
            Assert.Contains(incompatible.Blockers, item => item.Code == "update.host_incompatible");

            var hotSwapBlocked = await service.PlanAsync(new UpdatePlanRequest(Release("0.2.0"), UpdateApplyMode.HotSwap), ct);
            Assert.Contains(hotSwapBlocked.Blockers, item => item.Code == "update.hotswap_not_supported");

            var staging = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.DownloadAndStageAsync(partial.PlanId, null, ct));
            Assert.Equal("update.stager_unsupported", staging.Code);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task UpdateService_ApplyAsync_DryRunBlockedAndUnsupportedApplier_RecordHistory()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var scheduler = new WorkScheduler();
            using var service = CreateUpdateService(Path.Combine(root, "updates"), scheduler);
            var plan = await service.PlanAsync(new UpdatePlanRequest(Release("0.2.0"), UpdateApplyMode.Partial), ct);

            var dryRun = await service.ApplyAsync(plan.PlanId, new UpdateApplyOptions(UpdateApplyMode.Partial, DryRun: true), null, ct);
            Assert.True(dryRun.IsSuccess);
            Assert.Equal(UpdateStage.Deferred, dryRun.FinalStage);
            Assert.Single(dryRun.Components);
            Assert.False(dryRun.Components[0].Applied);
            Assert.Equal("0.2.0", dryRun.Components[0].ToVersion);

            var applied = await service.ApplyAsync(plan.PlanId, new UpdateApplyOptions(UpdateApplyMode.Partial), null, ct);
            Assert.False(applied.IsSuccess);
            Assert.Equal(UpdateStage.Failed, applied.FinalStage);
            Assert.Equal("update.applier_unsupported", applied.Error?.Code);
            var state = await service.GetStateAsync(ct);
            Assert.Equal(V("0.1.0"), state.CurrentVersion);
            Assert.Equal(UpdateStage.Failed, state.Stage);
            Assert.Single(state.History);
            Assert.Equal("update.applier_unsupported", state.History[0].ErrorCode);

            var blockedPlan = await service.PlanAsync(new UpdatePlanRequest(Release("0.2.0", minHost: "9.0.0"), UpdateApplyMode.Partial), ct);
            var blockedResult = await service.ApplyAsync(blockedPlan.PlanId, new UpdateApplyOptions(UpdateApplyMode.Partial), null, ct);
            Assert.False(blockedResult.IsSuccess);
            Assert.Equal("update.blocked", blockedResult.Error?.Code);
            Assert.Equal(ErrorKind.Permission, blockedResult.Error?.Kind);

            var missing = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.ApplyAsync(Guid.NewGuid(), new UpdateApplyOptions(UpdateApplyMode.Partial), null, ct));
            Assert.Equal("update.plan_not_found", missing.Code);

            var rollback = await service.RollbackAsync(null, null, ct);
            Assert.False(rollback.IsSuccess);
            Assert.Equal("update.rollback_point_not_found", rollback.Error?.Code);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task UpdateService_SettingsValidation_TokenAndOfflineImport()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var scheduler = new WorkScheduler();
            using var service = CreateUpdateService(Path.Combine(root, "updates"), scheduler);
            var invalidInterval = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.SaveSettingsAsync(new UpdateSettings { CheckInterval = TimeSpan.Zero }, ct));
            Assert.Equal("update.invalid_settings", invalidInterval.Code);
            var invalidMirror = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.SaveSettingsAsync(new UpdateSettings { MirrorBaseUrl = "http://mirror.example" }, ct));
            Assert.Equal("update.invalid_settings", invalidMirror.Code);
            await service.SaveSettingsAsync(new UpdateSettings { CheckInterval = TimeSpan.FromHours(1), MirrorBaseUrl = "https://mirror.example" }, ct);
            Assert.Equal(TimeSpan.FromHours(1), (await service.GetSettingsAsync(ct)).CheckInterval);
            Assert.Contains("https://mirror.example", (await service.GetSettingsAsync(ct)).MirrorBaseUrl, StringComparison.Ordinal);

            var invalidVersion = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.SetSkippedVersionAsync("not-a-version", ct));
            Assert.Equal("update.invalid_version", invalidVersion.Code);
            await service.SetSkippedVersionAsync(" 0.2.0 ", ct);
            Assert.Equal("0.2.0", (await service.GetSettingsAsync(ct)).SkippedVersion);
            await service.SetSkippedVersionAsync(null, ct);
            Assert.Null((await service.GetSettingsAsync(ct)).SkippedVersion);

            Assert.False(await service.HasGitHubTokenAsync(ct));
            await service.SetGitHubTokenAsync(" token-value ", ct);
            Assert.True(await service.HasGitHubTokenAsync(ct));
            await service.SetGitHubTokenAsync(null, ct);
            Assert.False(await service.HasGitHubTokenAsync(ct));

            var emptyPath = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.ImportOfflineAsync(" ", false, ct));
            Assert.Equal("update.package_path_required", emptyPath.Code);
            var missingPath = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.ImportOfflineAsync(Path.Combine(root, "missing.zip"), false, ct));
            Assert.Equal("update.package_not_found", missingPath.Code);
            var packagePath = Path.Combine(root, "package.zip");
            await File.WriteAllBytesAsync(packagePath, [1, 2, 3], ct);
            var unsupportedReader = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.ImportOfflineAsync(packagePath, false, ct));
            Assert.Equal("update.package_reader_unsupported", unsupportedReader.Code);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task UpdateService_ProgressStream_ReceivesStages_AndCancelIsIdempotent()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            using var scheduler = new WorkScheduler();
            var service = CreateUpdateService(Path.Combine(root, "updates"), scheduler);
            var progress = new List<UpdateProgress>();
            var pump = Task.Run(
                async () =>
                {
                    await foreach (var item in service.WatchProgressAsync(ct))
                    {
                        lock (progress)
                        {
                            progress.Add(item);
                        }
                    }
                },
                ct);
            var plan = await service.PlanAsync(new UpdatePlanRequest(Release("0.2.0"), UpdateApplyMode.Partial), ct);
            await service.ApplyAsync(plan.PlanId, new UpdateApplyOptions(UpdateApplyMode.Partial), null, ct);
            service.Dispose();
            await pump.WaitAsync(TimeSpan.FromSeconds(5), ct);
            Assert.Contains(progress, item => item.Stage == UpdateStage.Applying);
            Assert.Contains(progress, item => item.Stage == UpdateStage.Failed);

            using var cancelCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cancelCts.CancelAfter(TimeSpan.FromMilliseconds(40));
            var count = 0;
            await foreach (var _ in service.WatchProgressAsync(cancelCts.Token))
            {
                count++;
            }

            Assert.Equal(0, count);
            await service.CancelAsync(ct);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task HotSwapService_ListsPreflights_ReportsUnsupportedSwapAndRaisesEvent()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var hosts = new InMemoryComponentHostRegistry();
            var modules = new InMemoryModuleRegistry([new RealtimeModule(), new UpdateModule()]);
            var states = new FileUpdateStateStore(Path.Combine(root, "updates"));
            var coordinator = new BasicHotSwapCoordinator(hosts, modules);
            var service = new HotSwapService(coordinator, hosts, modules, states);
            Assert.Empty(await service.ListComponentsAsync(ct));

            var preflight = await service.PreflightAsync("missing-component", "0.2.0", ct);
            Assert.False(preflight.CanSwap);
            Assert.Contains(preflight.Blockers, item => item.Code == "update.component_not_found");
            Assert.Contains(preflight.Blockers, item => item.Code == "update.hotswap_unsupported");
            await Assert.ThrowsAsync<ArgumentException>(async () =>
                await service.PreflightAsync(" ", "0.2.0", ct));

            HotSwapResult? observed = null;
            service.HotSwapCompleted += result => observed = result;
            var swap = await service.SwapAsync(new HotSwapRequest("missing-component", "0.2.0"), null, ct);
            Assert.False(swap.IsSuccess);
            Assert.Equal(HotSwapStage.Failed, swap.FinalStage);
            Assert.Equal("update.hotswap_unsupported", swap.Error?.Code);
            Assert.NotNull(observed);
            Assert.Equal("missing-component", observed!.ComponentId);

            var invalidSwap = await Assert.ThrowsAsync<NetLensException>(async () =>
                await service.SwapAsync(new HotSwapRequest(" "), null, ct));
            Assert.Equal("update.hotswap_invalid_component", invalidSwap.Code);
            Assert.False(await service.RollbackAsync("missing-component", ct));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static UpdateService CreateUpdateService(string stateDirectory, IWorkScheduler scheduler)
    {
        var states = new FileUpdateStateStore(stateDirectory);
        var installed = new FileInstalledManifestStore(stateDirectory);
        return new UpdateService(
            new UnsupportedReleaseFeed(),
            new FileUpdateDownloader(),
            new FileUpdatePackageReader(),
            new FileUpdateManifestVerifier(),
            new BasicUpdatePlanner(),
            new EnvironmentUpdateSafetyEvaluator(),
            new UnsupportedUpdateStager(),
            new UnsupportedUpdateApplier(),
            new UnsupportedUpdaterLauncher(),
            new InMemoryRollbackManager(),
            states,
            installed,
            new InMemorySecretStore(),
            scheduler,
            environmentProvider: Env);
    }

    private static UpdateEnvironmentSnapshot Env() =>
        new(
            IsCapturing: false,
            IsProxyRunning: false,
            HasPausedBreakpoints: false,
            HasPendingIntercepts: false,
            ActiveExports: 0,
            ActiveSessions: 0,
            FreeDiskBytes: 10L * 1024 * 1024 * 1024,
            IsMeteredNetwork: false,
            IsElevated: false,
            LoadedModules: []);

    private static ReleaseInfo Release(
        string version,
        string? minHost = null,
        bool prerelease = false,
        ReleaseChannel channel = ReleaseChannel.Stable,
        UpdateApplyMode applyMode = UpdateApplyMode.Partial,
        HotSwapMode hotSwap = HotSwapMode.None)
    {
        var now = DateTimeOffset.UtcNow;
        var manifest = new UpdateManifest(
            "1.0",
            V(version),
            V(minHost ?? "0.1.0"),
            channel,
            now,
            [Component("core", "Core", UpdateComponentKind.Core, applyMode, hotSwap, 1024)],
            []);
        return new ReleaseInfo("v" + version, V(version), channel, prerelease, "Release " + version, "notes", now, "https://example.test/release", [], manifest);
    }

    private static UpdateComponentEntry Component(
        string id,
        string displayName,
        UpdateComponentKind kind,
        UpdateApplyMode applyMode,
        HotSwapMode hotSwap,
        long size) =>
        new(id, displayName, kind, V("0.2.0"), applyMode, hotSwap, IsOptional: false, RuntimeIdentifier: null, SizeBytes: size, Sha256: null, MinHostVersion: null, Dependencies: []);

    private static UpdatePlan PlanFor(string version)
    {
        var component = Component("core", "Core", UpdateComponentKind.Core, UpdateApplyMode.Partial, HotSwapMode.None, 100);
        return new UpdatePlan(
            Guid.NewGuid(),
            V(version),
            UpdateApplyMode.Partial,
            [component],
            [],
            100,
            100,
            false,
            false,
            [],
            [],
            DateTimeOffset.UtcNow);
    }

    private static WebRtcSession Session(long id, long captureSessionId, DateTimeOffset now, IReadOnlyList<RtpStreamStats> streams) =>
        new(id, captureSessionId, "call-" + id, null, null, [], null, [], streams, WebRtcKeySource.None, null, now, now);

    private static RtpStreamStats Stream(uint ssrc, bool decrypted) =>
        new(ssrc, MediaKind.Audio, 10, 0, 0, 1, null, 500, null, null, 9, null, null, decrypted);

    private static SrtpKeyMaterial Material(uint ssrc, string keyBase64, string saltBase64) =>
        new(ssrc, keyBase64, saltBase64, "AES_CM_128_HMAC_SHA1_80", null, WebRtcKeySource.None, DateTimeOffset.UtcNow);

    private static SemanticVersion V(string text)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version), $"非法版本：{text}");
        return version;
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), ct);
        }
    }

    private static void TryDelete(string directory)
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    private sealed class TestModule : IModule
    {
        public TestModule(string id, bool required, ModuleLoadTrigger trigger)
        {
            Descriptor = new ModuleDescriptor(id, id, "NetLens.Tests", required, trigger, SizeBudgetKB: 1);
        }

        public IModuleDescriptor Descriptor { get; }

        public ValueTask InitializeAsync(ModuleContext context, CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask StartAsync(CancellationToken ct) => ValueTask.CompletedTask;

        public ValueTask StopAsync(CancellationToken ct) => ValueTask.CompletedTask;
    }
}

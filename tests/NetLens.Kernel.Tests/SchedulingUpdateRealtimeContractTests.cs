namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Boundary;
using NetLens.Kernel.Capabilities;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.Scheduling;
using Xunit;

/// <summary>调度/更新/实时契约模型的纯函数与基础行为（不含服务与模块实现）。</summary>
public sealed class SchedulingUpdateRealtimeContractTests
{
    [Theory]
    [InlineData("1.2.3", 1, 2, 3, null, null)]
    [InlineData(" 10.20.30 ", 10, 20, 30, null, null)]
    [InlineData("1.2.3-alpha.1", 1, 2, 3, "alpha.1", null)]
    [InlineData("1.2.3-alpha+build.5", 1, 2, 3, "alpha", "build.5")]
    public void SemanticVersion_TryParse_AcceptsValidVersions(
        string text,
        int major,
        int minor,
        int patch,
        string? pre,
        string? build)
    {
        Assert.True(SemanticVersion.TryParse(text, out var version));
        Assert.Equal(major, version.Major);
        Assert.Equal(minor, version.Minor);
        Assert.Equal(patch, version.Patch);
        Assert.Equal(pre, version.PreRelease);
        Assert.Equal(build, version.BuildMetadata);
        Assert.Equal(pre is not null, version.IsPreRelease);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("1.2")]
    [InlineData("1.2.3.4")]
    [InlineData("1.a.3")]
    [InlineData("1.2.3-")]
    [InlineData("1.2.3+")]
    [InlineData("1.2.3-alpha_1")]
    [InlineData("v1.2.3")]
    public void SemanticVersion_TryParse_RejectsInvalidVersions(string? text)
    {
        Assert.False(SemanticVersion.TryParse(text, out var version));
        Assert.Equal(default, version);
    }

    [Fact]
    public void SemanticVersion_CompareTo_FollowsSemVerPrecedence()
    {
        Assert.True(SemanticVersion.TryParse("1.0.0-alpha", out var alpha));
        Assert.True(SemanticVersion.TryParse("1.0.0-alpha.1", out var alpha1));
        Assert.True(SemanticVersion.TryParse("1.0.0-alpha.beta", out var alphaBeta));
        Assert.True(SemanticVersion.TryParse("1.0.0-beta", out var beta));
        Assert.True(SemanticVersion.TryParse("1.0.0", out var release));
        Assert.True(SemanticVersion.TryParse("1.0.0+build.9", out var withBuild));

        Assert.True(alpha < alpha1);
        Assert.True(alpha1 < alphaBeta);
        Assert.True(alphaBeta < beta);
        Assert.True(beta < release);
        Assert.Equal(0, release.CompareTo(withBuild));
        Assert.True(release > alpha);
        var alphaCopy = alpha;
        Assert.True(alpha <= alphaCopy);
        Assert.True(release >= withBuild);
        Assert.Equal("1.2.3-alpha+build.5", new SemanticVersion(1, 2, 3, "alpha", "build.5").ToString());
    }

    [Fact]
    public void GitHubFeedOptions_BuildsReleasesUriAndMirrorAssetUrl()
    {
        var options = new GitHubFeedOptions { Owner = "acme", Repo = "netlens" };
        Assert.Equal("https://api.github.com/repos/acme/netlens/releases?per_page=10", options.ReleasesUri(10).ToString());

        var asset = new UpdateAsset("netlens.zip", "https://github.com/acme/netlens/releases/download/v1/netlens.zip", 42, null, UpdateAssetKind.Package);
        Assert.Equal(asset.DownloadUrl, options.AssetDownloadUrl(asset));

        var mirrored = options with { MirrorBaseUrl = "https://mirror.example/base/" };
        Assert.Equal("https://mirror.example/base/netlens.zip", mirrored.AssetDownloadUrl(asset));
    }

    [Fact]
    public void ReleaseAndManifest_ComputedPredicates_MatchContract()
    {
        var release = new ReleaseInfo(
            "v1.2.0",
            new SemanticVersion(1, 2, 0),
            ReleaseChannel.Stable,
            IsPrerelease: false,
            "Title",
            "Notes",
            DateTimeOffset.UnixEpoch,
            "https://example.invalid/release",
            []);
        Assert.True(release.IsNewerThan(new SemanticVersion(1, 1, 9)));
        Assert.False(release.IsNewerThan(new SemanticVersion(1, 2, 0)));

        var manifest = new UpdateManifest(
            "1",
            new SemanticVersion(1, 2, 0),
            new SemanticVersion(1, 1, 0),
            ReleaseChannel.Stable,
            DateTimeOffset.UnixEpoch,
            [],
            []);
        Assert.True(manifest.IsCompatibleWith(new SemanticVersion(1, 1, 0)));
        Assert.False(manifest.IsCompatibleWith(new SemanticVersion(1, 0, 9)));

        var plan = new UpdatePlan(
            Guid.NewGuid(),
            new SemanticVersion(1, 2, 0),
            UpdateApplyMode.Overwrite,
            [],
            [],
            0,
            0,
            RequiresRestart: true,
            CanHotSwap: false,
            [new UpdateBlocker("UPD.X", UpdateBlockerSeverity.Blocker, "blocked")],
            [],
            DateTimeOffset.UnixEpoch);
        Assert.True(plan.IsBlocked);
        Assert.False((plan with { Blockers = [] }).IsBlocked);
    }

    [Fact]
    public void MemoryLease_ResizeAndDisposeAreIdempotent()
    {
        var releases = 0;
        long resizedTo = 0;
        var lease = new MemoryLease(
            MemoryLeaseKind.Cache,
            "cache:test",
            64,
            (_, bytes) => resizedTo = bytes,
            _ => releases++);
        Assert.True(lease.IsValid);
        Assert.Equal(64, lease.Bytes);
        Assert.Equal(MemoryLeaseKind.Cache, lease.Kind);
        Assert.Equal("cache:test", lease.Account);

        Assert.True(lease.TryResize(128));
        Assert.Equal(128, lease.Bytes);
        Assert.Equal(128, resizedTo);

        lease.Dispose();
        lease.Dispose();
        Assert.Equal(1, releases);
        Assert.False(lease.IsValid);
        Assert.False(lease.TryResize(256));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MemoryLease(MemoryLeaseKind.Cache, "acct", -1));
    }

    [Fact]
    public void ModuleLease_DisposeIsIdempotent()
    {
        var releases = 0;
        var lease = new ModuleLease("proxy", _ => releases++);
        Assert.Equal("proxy", lease.ModuleId);
        Assert.False(lease.IsReleased);

        lease.Dispose();
        lease.Dispose();
        Assert.Equal(1, releases);
        Assert.True(lease.IsReleased);
    }

    [Fact]
    public void SchedulingDefaults_MatchDocument()
    {
        var schedule = new ScheduleOptions { Name = "work" };
        Assert.Equal(WorkLane.Interactive, schedule.Lane);
        Assert.Equal(WorkPriority.Normal, schedule.Priority);
        Assert.Equal(WorkOverflowPolicy.Reject, schedule.Overflow);
        Assert.False(schedule.RequireLease);
        Assert.Equal(TimeSpan.FromSeconds(2), schedule.QueueTimeout);

        var lane = new LanePolicy { Lane = WorkLane.Realtime };
        Assert.Equal(ThreadingKind.LimiterOnPool, lane.Threading);
        Assert.Equal(WorkOverflowPolicy.Reject, lane.Overflow);
        Assert.Equal(TimeSpan.FromSeconds(30), lane.DefaultTimeout);

        var scheduler = new SchedulerOptions();
        Assert.Equal(2, scheduler.MaxParallelModuleInit);
        Assert.Equal(TimeSpan.FromSeconds(5), scheduler.ModuleInitTimeout);
        Assert.Equal(TimeSpan.FromSeconds(60), scheduler.WarmUnloadIdle);
        Assert.Equal(TimeSpan.FromSeconds(5), scheduler.ShutdownGrace);

        var limits = new ProcessLimits();
        Assert.Equal(3, limits.MaxRestarts);
        Assert.Equal(TimeSpan.FromSeconds(1), limits.RestartBackoffBase);
        Assert.True(limits.KillTreeOnStop);
    }

    [Fact]
    public void HostedComponentDescriptor_SupportsChecksHosts()
    {
        var descriptor = new HostedComponentDescriptor(
            "worker.realtime",
            "Realtime Worker",
            HostedComponentKind.Worker,
            "NetLens.Worker.Realtime",
            [HostProfile.Desktop, HostProfile.Cli],
            ModuleLoadTrigger.OnDemand,
            BindingMode.Auto,
            "IRealtimeSessionStore",
            1,
            0,
            new HashSet<string>(StringComparer.Ordinal),
            new WorkerLimits(256, 25, 4, 16, TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(10)),
            new RestartPolicy(),
            TimeSpan.FromMinutes(5),
            Optional: true,
            RequiresElevation: false);

        Assert.True(descriptor.Supports(HostProfile.Desktop));
        Assert.True(descriptor.Supports(HostProfile.Cli));
        Assert.False(descriptor.Supports(HostProfile.MobileIos));
    }

    [Fact]
    public void SrtpKeyMaterial_ToRedactedString_DoesNotLeakKeyMaterial()
    {
        var material = new SrtpKeyMaterial(
            Ssrc: 7,
            MasterKeyBase64: "c2VjcmV0LWtleQ==",
            MasterSaltBase64: "c2FsdA==",
            ProtectionProfile: "SRTP_AES128_CM_HMAC_SHA1_80",
            ClientRandomHex: null,
            WebRtcKeySource.ManualImported,
            DateTimeOffset.UnixEpoch);

        var text = material.ToRedactedString();
        Assert.Contains("ManualImported", text, StringComparison.Ordinal);
        Assert.Contains("Ssrc=7", text, StringComparison.Ordinal);
        Assert.DoesNotContain("c2VjcmV0LWtleQ==", text, StringComparison.Ordinal);
        Assert.DoesNotContain("c2FsdA==", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FaultEvent_CarriesStructuredError()
    {
        var fault = new FaultEvent(
            Guid.NewGuid(),
            DateTimeOffset.UnixEpoch,
            FaultSeverity.Degraded,
            "Modules.Update",
            "CheckAsync",
            new ErrorInfo(ErrorKind.Network, "upd.network", "network down"),
            UserVisible: false,
            UserMessage: null,
            Guid.Empty);
        Assert.Equal(FaultSeverity.Degraded, fault.Severity);
        Assert.Equal("upd.network", fault.Error.Code);
    }
}

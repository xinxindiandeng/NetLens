namespace NetLens.WeChat.Tests;

using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;
using Xunit;

/// <summary>包保留策略（F329）：按数量与天数清理，只动 <c>data/wechat</c> 内产物。</summary>
public sealed class MiniProgramRetentionTests
{
    [Fact]
    public async Task ApplyRetention_KeepsNewestAndDeletesOverflow()
    {
        using var root = new TempRoot();
        var service = await NewServiceAsync(root);
        var ids = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            var path = root.File($"pkg{index}.wxapkg");
            File.WriteAllBytes(path, WxapkgFixture.BuildPlain(($"app{index}.js", "1"u8.ToArray())));
            File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1 + index, 0, 0, 0, DateTimeKind.Utc));
            ids.Add((await service.ImportAsync(path, appId: null, CancellationToken.None)).Id);
        }

        var deleted = await service.ApplyRetentionAsync(
            new MiniProgramRetentionPolicy(MaxPackages: 2),
            CancellationToken.None);

        Assert.Equal(ids[0], Assert.Single(deleted));
        var remaining = await service.ListAsync(CancellationToken.None);
        Assert.Equal(2, remaining.Count);
        Assert.DoesNotContain(remaining, package => package.Id == ids[0]);
    }

    [Fact]
    public async Task ApplyRetention_DeletesPackagesOlderThanMaxAge()
    {
        using var root = new TempRoot();
        var service = await NewServiceAsync(root);
        var now = new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero);
        var oldPath = root.File("old.wxapkg");
        File.WriteAllBytes(oldPath, WxapkgFixture.BuildPlain(("old.js", "1"u8.ToArray())));
        File.SetLastWriteTimeUtc(oldPath, now.AddDays(-30).UtcDateTime);
        var oldId = (await service.ImportAsync(oldPath, appId: null, CancellationToken.None)).Id;
        var freshPath = root.File("fresh.wxapkg");
        File.WriteAllBytes(freshPath, WxapkgFixture.BuildPlain(("fresh.js", "1"u8.ToArray())));
        File.SetLastWriteTimeUtc(freshPath, now.AddDays(-1).UtcDateTime);
        var freshId = (await service.ImportAsync(freshPath, appId: null, CancellationToken.None)).Id;

        var deleted = await service.ApplyRetentionAsync(
            new MiniProgramRetentionPolicy(MaxPackages: 0, MaxAgeDays: 7),
            CancellationToken.None,
            now);

        Assert.Equal(oldId, Assert.Single(deleted));
        var remaining = Assert.Single(await service.ListAsync(CancellationToken.None));
        Assert.Equal(freshId, remaining.Id);
    }

    [Fact]
    public async Task ApplyRetention_WithoutLimits_DeletesNothing()
    {
        using var root = new TempRoot();
        var service = await NewServiceAsync(root);
        var path = root.File("pkg.wxapkg");
        File.WriteAllBytes(path, WxapkgFixture.BuildPlain(("app.js", "1"u8.ToArray())));
        _ = await service.ImportAsync(path, appId: null, CancellationToken.None);

        var deleted = await service.ApplyRetentionAsync(
            new MiniProgramRetentionPolicy(MaxPackages: 0, MaxAgeDays: 0),
            CancellationToken.None);

        Assert.Empty(deleted);
        Assert.Single(await service.ListAsync(CancellationToken.None));
    }

    private static async Task<MiniProgramPackageService> NewServiceAsync(TempRoot root)
    {
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        return new MiniProgramPackageService(dataRoot, gate: gate);
    }
}

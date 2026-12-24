namespace NetLens.WeChat.Tests;

using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;
using Xunit;

/// <summary>清单聚合（F323）与静态风险扫描（F324）。</summary>
public sealed class MiniProgramInspectorTests
{
    [Fact]
    public async Task Inventory_ParsesPagesSubPackagesAndKindCounts()
    {
        var (service, packageId) = await CreatePackageAsync(
            ("app.json", """
                { "pages": ["pages/index/index", "pages/logs/logs"],
                  "subPackages": [{ "root": "packageA", "pages": ["pages/cat/cat"] }] }
                """u8.ToArray()),
            ("pages/index/index.js", "Page({})"u8.ToArray()),
            ("logo.png", [0x89, 0x50, 0x4E, 0x47]));

        var inventory = await new MiniProgramInspector(service).BuildInventoryAsync(packageId, CancellationToken.None);

        Assert.Equal(packageId, inventory.PackageId);
        Assert.Equal(2, inventory.Pages.Count);
        Assert.Equal("pages/logs/logs", inventory.Pages[1]);
        var sub = Assert.Single(inventory.SubPackages);
        Assert.Equal("packageA", sub.Root);
        Assert.Equal(["pages/cat/cat"], sub.Pages);
        Assert.Equal(1, inventory.KindCounts[MiniProgramFileKind.JavaScript]);
        Assert.Equal(1, inventory.KindCounts[MiniProgramFileKind.Image]);
    }

    [Fact]
    public async Task Scan_FlagsPlainHttpSecretEvalAndSensitiveApi()
    {
        var (service, packageId) = await CreatePackageAsync(
            ("app.json", """{ "pages": [] }"""u8.ToArray()),
            ("utils/net.js", """
                const base = "http://api.example.com:8080/v1";
                wx.getLocation({ type: "wgs84" });
                const appSecret = "abcdef123456";
                eval("1 + 1");
                """u8.ToArray()));

        var risks = await new MiniProgramInspector(service).ScanRisksAsync(packageId, CancellationToken.None);

        Assert.Contains(risks, risk => risk.RuleId == "wx.risk.plain-http" && risk.File == "utils/net.js");
        Assert.Contains(risks, risk => risk.RuleId == "wx.risk.sensitive-api");
        Assert.Contains(risks, risk => risk.RuleId == "wx.risk.hardcoded-secret" && risk.Level == MiniProgramRiskLevel.High);
        Assert.Contains(risks, risk => risk.RuleId == "wx.risk.dynamic-exec");
        Assert.All(risks, risk => Assert.False(string.IsNullOrWhiteSpace(risk.Evidence)));
    }

    [Fact]
    public async Task Scan_SkipsBinaryAndOversizedEntries()
    {
        var (service, packageId) = await CreatePackageAsync(
            ("app.js", "eval('x')"u8.ToArray()),
            ("blob.js", [0xFF, 0xFE, 0x00])
        );

        var risks = await new MiniProgramInspector(service, maxScanBytesPerFile: 16).ScanRisksAsync(packageId, CancellationToken.None);

        Assert.Contains(risks, risk => risk.File == "app.js");
        Assert.DoesNotContain(risks, risk => risk.File == "blob.js");
    }

    private static async Task<(MiniProgramPackageService Service, string PackageId)> CreatePackageAsync(
        params (string Name, byte[] Content)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "netlens-inspector-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var dataRoot = Path.Combine(root, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = Path.Combine(root, "pkg.wxapkg");
        File.WriteAllBytes(source, WxapkgFixture.BuildPlain(files));
        var imported = await service.ImportAsync(source, appId: null, CancellationToken.None);
        await service.UnpackAsync(imported.Id, new UnpackOptions(), CancellationToken.None);
        return (service, imported.Id);
    }
}

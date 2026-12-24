namespace NetLens.WeChat.Tests;

using NetLens.Kernel.WeChat;
using NetLens.Modules.WeChat;
using NetLens.Services.WeChat;
using Xunit;

/// <summary>服务门面主链：合规门禁 → 导入 → 解密解包 → 元数据状态。</summary>
public sealed class MiniProgramPackageServiceTests
{
    [Fact]
    public async Task ImportThenUnpack_UpdatesStatusAndWritesFiles()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = root.File("pkg.wxapkg");
        File.WriteAllBytes(source, V1MmwxDecryptor.EncryptForTesting(
            WxapkgFixture.BuildEncryptablePlain(("app.js", "1"u8.ToArray())),
            WxapkgFixture.AppId));

        var imported = await service.ImportAsync(source, WxapkgFixture.AppId, CancellationToken.None);
        Assert.Equal(WxapkgFormatKind.V1Mmwx, imported.Format);
        Assert.Equal(MiniProgramPackageStatus.Discovered, imported.Status);

        var result = await service.UnpackAsync(
            imported.Id,
            new UnpackOptions(AppId: WxapkgFixture.AppId),
            CancellationToken.None);

        Assert.True(result.Decrypted);
        Assert.True(File.Exists(Path.Combine(result.OutputDir, "app.js")));
        var stored = await service.ListAsync(CancellationToken.None);
        var package = Assert.Single(stored);
        Assert.Equal(MiniProgramPackageStatus.Unpacked, package.Status);
        Assert.Equal(2, package.FileCount);
        Assert.Equal(result.OutputDir, package.OutputDir);
    }

    [Fact]
    public async Task ReadDecodedAsync_BeautifiesJson()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = root.File("pkg.wxapkg");
        File.WriteAllBytes(source, WxapkgFixture.BuildPlain(("app.json", "{\"pages\":[\"a\"]}"u8.ToArray())));
        var imported = await service.ImportAsync(source, appId: null, CancellationToken.None);
        _ = await service.UnpackAsync(imported.Id, new UnpackOptions(), CancellationToken.None);

        var decoded = await service.ReadDecodedAsync(imported.Id, "app.json", 0, CancellationToken.None);

        Assert.True(decoded.Formatted);
        Assert.Contains("\"pages\": [", decoded.Text, StringComparison.Ordinal);
        Assert.Null(decoded.Notice);
    }

    [Fact]
    public async Task UnpackWithoutConsent_RejectedWithWx2005()
    {
        using var root = new TempRoot();
        var service = new MiniProgramPackageService(Path.Combine(root.Path, "data"), gate: new FileWeChatComplianceGate(Path.Combine(root.Path, "data")));

        var error = await Assert.ThrowsAsync<WxapkgException>(
            () => service.ImportAsync(root.File("missing.wxapkg"), appId: null, CancellationToken.None));

        Assert.Equal("WX-2005", error.Code);
    }

    [Fact]
    public async Task FailedUnpack_StoresErrorCode()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = root.File("enc.wxapkg");
        File.WriteAllBytes(source, V1MmwxDecryptor.EncryptForTesting(
            WxapkgFixture.BuildEncryptablePlain(("app.js", "1"u8.ToArray())),
            WxapkgFixture.AppId));
        var imported = await service.ImportAsync(source, appId: null, CancellationToken.None);

        await Assert.ThrowsAsync<WxapkgException>(
            () => service.UnpackAsync(imported.Id, new UnpackOptions(), CancellationToken.None));

        var package = Assert.Single(await service.ListAsync(CancellationToken.None));
        Assert.Equal(MiniProgramPackageStatus.Failed, package.Status);
        Assert.Equal("WX-3002", package.ErrorCode);
    }
}

namespace NetLens.WeChat.Tests;

using System.Security.Cryptography;
using NetLens.Kernel.WeChat;
using NetLens.Modules.WeChat;
using NetLens.Services.WeChat;
using Xunit;

/// <summary>服务门面：授权门禁、默认 appid 回退、清单/文件读取、删除级联与边界校验。</summary>
public sealed class MiniProgramPackageInspectionTests
{
    [Fact]
    public async Task Unpack_UsesStoredAppId_WhenCallerOmitsAppId()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = root.File("pkg.wxapkg");
        File.WriteAllBytes(source, V1MmwxDecryptor.EncryptForTesting(
            WxapkgFixture.BuildEncryptablePlain(("app.js", "console.log('hi')"u8.ToArray())),
            WxapkgFixture.AppId));

        var imported = await service.ImportAsync(source, WxapkgFixture.AppId, CancellationToken.None);
        var result = await service.UnpackAsync(imported.Id, new UnpackOptions(), CancellationToken.None);

        Assert.True(result.Decrypted);
        Assert.Equal(2, result.FileCount);
        var stored = Assert.Single(await service.ListAsync(CancellationToken.None));
        Assert.Equal(MiniProgramPackageStatus.Unpacked, stored.Status);
        Assert.Equal(WxapkgFixture.AppId, stored.AppId);
    }

    [Fact]
    public async Task ManifestAndReadFile_ReturnTextBinaryTruncatedAndGuards()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var appJs = "console.log('hi');"u8.ToArray();
        var bin = new byte[] { 0xFF, 0xFE, 0x00, 0x01 };
        var source = root.File("plain.wxapkg");
        File.WriteAllBytes(source, WxapkgFixture.BuildPlain(("app.js", appJs), ("data.bin", bin)));

        var imported = await service.ImportAsync(source, appId: null, CancellationToken.None);
        Assert.Equal(WxapkgFormatKind.PlainWxapkg, imported.Format);
        var unpacked = await service.UnpackAsync(imported.Id, new UnpackOptions(), CancellationToken.None);

        var manifest = await service.GetManifestAsync(imported.Id, CancellationToken.None);
        Assert.Equal(imported.Id, manifest.PackageId);
        Assert.False(manifest.Decrypted);
        Assert.Equal(2, manifest.Files.Count);
        Assert.Equal(appJs.Length + bin.Length, manifest.TotalBytes);
        var appEntry = manifest.Files.Single(file => file.Path == "app.js");
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(appJs)), appEntry.Sha256);

        var app = await service.ReadFileAsync(imported.Id, "app.js", maxBytes: 0, CancellationToken.None);
        Assert.True(app.IsText);
        Assert.Equal("console.log('hi');", app.Text);
        Assert.False(app.Truncated);
        Assert.Equal(MiniProgramFileKind.JavaScript, app.Kind);
        Assert.Equal(appEntry.Sha256, app.Sha256);

        var truncated = await service.ReadFileAsync(imported.Id, "app.js", maxBytes: 5, CancellationToken.None);
        Assert.True(truncated.IsText);
        Assert.Equal("conso", truncated.Text);
        Assert.True(truncated.Truncated);
        Assert.Equal(appEntry.Size, truncated.SizeBytes);

        var binary = await service.ReadFileAsync(imported.Id, "data.bin", maxBytes: 0, CancellationToken.None);
        Assert.False(binary.IsText);
        Assert.Equal(string.Empty, binary.Text);
        Assert.False(binary.Truncated);

        var traversal = await Assert.ThrowsAsync<WxapkgException>(
            () => service.ReadFileAsync(imported.Id, "../evil.js", maxBytes: 0, CancellationToken.None));
        Assert.Equal("WX-3004", traversal.Code);

        var manifestSelf = await Assert.ThrowsAsync<WxapkgException>(
            () => service.ReadFileAsync(imported.Id, "manifest.json", maxBytes: 0, CancellationToken.None));
        Assert.Equal("WX-2003", manifestSelf.Code);

        var missing = await Assert.ThrowsAsync<WxapkgException>(
            () => service.ReadFileAsync(imported.Id, "missing.js", maxBytes: 0, CancellationToken.None));
        Assert.Equal("WX-2003", missing.Code);

        Assert.True(File.Exists(Path.Combine(unpacked.OutputDir, "app.js")));
    }

    [Fact]
    public async Task TruncatedMultibyteUtf8_RemainsTextAndDropsPartialTail()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = root.File("zh.wxapkg");
        var content = "你好世界"u8.ToArray();
        File.WriteAllBytes(source, WxapkgFixture.BuildPlain(("zh.js", content)));
        var imported = await service.ImportAsync(source, appId: null, CancellationToken.None);
        await service.UnpackAsync(imported.Id, new UnpackOptions(), CancellationToken.None);

        // 前 4 字节 = 完整「你」+「好」的首字节，截断后应回退 1 字节而不是判成二进制。
        var result = await service.ReadFileAsync(imported.Id, "zh.js", maxBytes: 4, CancellationToken.None);

        Assert.True(result.IsText);
        Assert.Equal("你", result.Text);
        Assert.True(result.Truncated);
    }

    [Fact]
    public async Task ManifestAndRead_BeforeUnpackOrUnknownPackage_ReturnWx2003()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = root.File("plain.wxapkg");
        File.WriteAllBytes(source, WxapkgFixture.BuildPlain(("app.js", "x"u8.ToArray())));
        var imported = await service.ImportAsync(source, appId: null, CancellationToken.None);

        var notUnpacked = await Assert.ThrowsAsync<WxapkgException>(() => service.GetManifestAsync(imported.Id, CancellationToken.None));
        Assert.Equal("WX-2003", notUnpacked.Code);
        var readBeforeUnpack = await Assert.ThrowsAsync<WxapkgException>(
            () => service.ReadFileAsync(imported.Id, "app.js", maxBytes: 0, CancellationToken.None));
        Assert.Equal("WX-2003", readBeforeUnpack.Code);
        var unknown = await Assert.ThrowsAsync<WxapkgException>(() => service.GetManifestAsync("nope", CancellationToken.None));
        Assert.Equal("WX-2003", unknown.Code);
    }

    [Fact]
    public async Task WithoutConsent_ListManifestReadDelete_AreRejectedWithWx2005()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var service = new MiniProgramPackageService(dataRoot, gate: new FileWeChatComplianceGate(dataRoot));
        var token = TestContext.Current.CancellationToken;

        var list = await Assert.ThrowsAsync<WxapkgException>(() => service.ListAsync(token));
        var manifest = await Assert.ThrowsAsync<WxapkgException>(() => service.GetManifestAsync("pkg", token));
        var read = await Assert.ThrowsAsync<WxapkgException>(() => service.ReadFileAsync("pkg", "app.js", maxBytes: 0, token));
        var delete = await Assert.ThrowsAsync<WxapkgException>(() => service.DeleteAsync("pkg", token));

        Assert.Equal("WX-2005", list.Code);
        Assert.Equal("WX-2005", manifest.Code);
        Assert.Equal("WX-2005", read.Code);
        Assert.Equal("WX-2005", delete.Code);
    }

    [Fact]
    public async Task Delete_RemovesRecordAndArtifacts_UnknownPackageThrowsWx2003()
    {
        using var root = new TempRoot();
        var dataRoot = Path.Combine(root.Path, "data");
        var gate = new FileWeChatComplianceGate(dataRoot);
        await gate.AcceptAsync(CancellationToken.None);
        var service = new MiniProgramPackageService(dataRoot, gate: gate);
        var source = root.File("plain.wxapkg");
        File.WriteAllBytes(source, WxapkgFixture.BuildPlain(("app.js", "x"u8.ToArray())));
        var imported = await service.ImportAsync(source, appId: null, CancellationToken.None);
        var unpacked = await service.UnpackAsync(imported.Id, new UnpackOptions(), CancellationToken.None);
        Assert.True(Directory.Exists(unpacked.OutputDir));

        await service.DeleteAsync(imported.Id, CancellationToken.None);

        Assert.Empty(await service.ListAsync(CancellationToken.None));
        Assert.False(Directory.Exists(unpacked.OutputDir));
        var again = await Assert.ThrowsAsync<WxapkgException>(() => service.DeleteAsync(imported.Id, CancellationToken.None));
        Assert.Equal("WX-2003", again.Code);
    }
}

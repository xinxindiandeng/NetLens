namespace NetLens.Services.Tests;

using System.Buffers.Binary;
using System.Text;
using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Primitives;
using NetLens.Kernel.WeChat;
using NetLens.Services.WeChat;
using Xunit;

/// <summary>
/// 微信/小程序应用层用例测试：授权门禁（WX-2005）、空值校验码（app.wechat.*）、
/// 服务异常到 <see cref="ErrorInfo"/> 的映射以及列表/文件 DTO 字段口径。
/// </summary>
public sealed class WeChatUseCaseTests : IDisposable
{
    private readonly string _workspace = Path.Combine(Path.GetTempPath(), "netlens-wechat-usecase-", Guid.NewGuid().ToString("N"));

    public WeChatUseCaseTests() => Directory.CreateDirectory(_workspace);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_workspace, recursive: true);
        }
        catch (IOException)
        {
            // 忽略临时目录清理失败。
        }
    }

    [Fact]
    public async Task ConsentUseCase_GatesAllPackageOperations()
    {
        var host = new WxUseCaseHost(_workspace);
        var packagePath = host.WritePlain("gate.wxapkg", ("app.js", "console.log('hi');"u8.ToArray()));

        // 未授权：全部读写被门禁拒绝为 Validation + WX-2005。
        Assert.False((await host.Consent.GetStatusAsync(CancellationToken.None)).Value!.Accepted);
        AssertBlocked(await host.List.ExecuteAsync(CancellationToken.None));
        AssertBlocked(await host.Import.ExecuteAsync(packagePath, null, CancellationToken.None));
        AssertBlocked(await host.Unpack.ExecuteAsync("pkg", null, false, CancellationToken.None));
        AssertBlocked(await host.Delete.ExecuteAsync("pkg", CancellationToken.None));
        AssertBlocked(await host.ListFiles.ExecuteAsync("pkg", CancellationToken.None));
        AssertBlocked(await host.ReadFile.ExecuteAsync("pkg", "app.js", 0, CancellationToken.None));

        // 确认授权后列表可读且为空。
        var accepted = await host.Consent.AcceptAsync(CancellationToken.None);
        Assert.True(accepted.IsSuccess);
        Assert.True(accepted.Value!.Accepted);
        var listed = await host.List.ExecuteAsync(CancellationToken.None);
        Assert.True(listed.IsSuccess);
        Assert.Empty(listed.Value!);

        // 撤回授权后立即重新被门禁拒绝。
        var revoked = await host.Consent.RevokeAsync(CancellationToken.None);
        Assert.True(revoked.IsSuccess);
        Assert.False(revoked.Value!.Accepted);
        AssertBlocked(await host.List.ExecuteAsync(CancellationToken.None));
    }

    [Fact]
    public async Task PackageUseCases_MapDtosAndErrorsEndToEnd()
    {
        var host = new WxUseCaseHost(_workspace);
        await host.Consent.AcceptAsync(CancellationToken.None);
        var appJs = "console.log('hi');"u8.ToArray();
        var binary = new byte[] { 0xFF, 0xFE, 0x00, 0x01 };
        var packagePath = host.WritePlain("plain.wxapkg", ("app.js", appJs), ("data.bin", binary));

        // 空值校验：统一 Validation + app.wechat.* 业务码。
        AssertEmptyPath(await host.Import.ExecuteAsync("  ", null, CancellationToken.None));
        AssertEmptyPackage(await host.Unpack.ExecuteAsync(" ", null, false, CancellationToken.None));
        AssertEmptyPackage(await host.Delete.ExecuteAsync(" ", CancellationToken.None));
        AssertEmptyPackage(await host.ListFiles.ExecuteAsync(" ", CancellationToken.None));
        AssertEmptyPackage(await host.ReadFile.ExecuteAsync(" ", "app.js", 0, CancellationToken.None));
        AssertEmptyPath(await host.ReadFile.ExecuteAsync("pkg", " ", 0, CancellationToken.None));

        // 导入只登记不探测解包：显示名取文件名（无扩展名）、格式与状态映射为字符串。
        var imported = await host.Import.ExecuteAsync(packagePath, null, CancellationToken.None);
        Assert.True(imported.IsSuccess);
        var dto = imported.Value!;
        Assert.Equal("plain", dto.DisplayName);
        Assert.Equal("PlainWxapkg", dto.Format);
        Assert.Equal(MiniProgramPackageStatus.Discovered, dto.Status);
        Assert.Null(dto.AppId);
        Assert.Null(dto.ErrorCode);
        Assert.Null(dto.FileCount);
        Assert.Equal(new FileInfo(packagePath).Length, dto.SizeBytes);

        var listed = await host.List.ExecuteAsync(CancellationToken.None);
        Assert.True(listed.IsSuccess);
        var item = Assert.Single(listed.Value!);
        Assert.Equal(dto.Id, item.Id);

        // 未解包时读取产物清单/文件：WX-2003。
        var notUnpacked = await host.ListFiles.ExecuteAsync(dto.Id, CancellationToken.None);
        Assert.Equal("WX-2003", notUnpacked.Error!.Code);
        Assert.Equal(ErrorKind.Validation, notUnpacked.Error.Kind);

        var unpacked = await host.Unpack.ExecuteAsync(dto.Id, null, false, CancellationToken.None);
        Assert.True(unpacked.IsSuccess);
        var result = unpacked.Value!;
        Assert.Equal(2, result.FileCount);
        Assert.Equal(appJs.Length + binary.Length, result.TotalBytes);
        Assert.False(result.Decrypted);
        Assert.True(File.Exists(result.ManifestPath));

        // 解包后状态与文件计数回写，列表与文件清单口径一致。
        var afterUnpack = Assert.Single((await host.List.ExecuteAsync(CancellationToken.None)).Value!);
        Assert.Equal(MiniProgramPackageStatus.Unpacked, afterUnpack.Status);
        Assert.Equal(2, afterUnpack.FileCount);

        var files = await host.ListFiles.ExecuteAsync(dto.Id, CancellationToken.None);
        Assert.True(files.IsSuccess);
        Assert.Contains(files.Value!, file => file.Path == "app.js" && file.Kind == "JavaScript" && file.Size == appJs.Length);
        Assert.Contains(files.Value!, file => file.Path == "data.bin" && file.Kind == "Other" && file.Size == binary.Length);

        // 文本/截断/二进制与越界、缺失路径的映射。
        var text = await host.ReadFile.ExecuteAsync(dto.Id, "app.js", 0, CancellationToken.None);
        Assert.True(text.IsSuccess);
        Assert.True(text.Value!.IsText);
        Assert.Equal("console.log('hi');", text.Value.Text);
        Assert.False(text.Value.Truncated);
        Assert.Equal("JavaScript", text.Value.Kind);

        var truncated = await host.ReadFile.ExecuteAsync(dto.Id, "app.js", 5, CancellationToken.None);
        Assert.True(truncated.IsSuccess);
        Assert.Equal("conso", truncated.Value!.Text);
        Assert.True(truncated.Value.Truncated);
        Assert.Equal(appJs.Length, truncated.Value.SizeBytes);

        var bin = await host.ReadFile.ExecuteAsync(dto.Id, "data.bin", 0, CancellationToken.None);
        Assert.True(bin.IsSuccess);
        Assert.False(bin.Value!.IsText);
        Assert.Equal(string.Empty, bin.Value.Text);

        var traversal = await host.ReadFile.ExecuteAsync(dto.Id, "../evil.js", 0, CancellationToken.None);
        Assert.Equal("WX-3004", traversal.Error!.Code);
        Assert.Equal(ErrorKind.Validation, traversal.Error.Kind);

        var missing = await host.ReadFile.ExecuteAsync(dto.Id, "missing.js", 0, CancellationToken.None);
        Assert.Equal("WX-2003", missing.Error!.Code);

        // 重复解包未指定覆盖：WX-3005；删除后再次删除：WX-2003。
        var exists = await host.Unpack.ExecuteAsync(dto.Id, null, false, CancellationToken.None);
        Assert.Equal("WX-3005", exists.Error!.Code);

        var overwritten = await host.Unpack.ExecuteAsync(dto.Id, null, true, CancellationToken.None);
        Assert.True(overwritten.IsSuccess);

        var deleted = await host.Delete.ExecuteAsync(dto.Id, CancellationToken.None);
        Assert.True(deleted.IsSuccess);
        Assert.Empty((await host.List.ExecuteAsync(CancellationToken.None)).Value!);
        var deletedAgain = await host.Delete.ExecuteAsync(dto.Id, CancellationToken.None);
        Assert.Equal("WX-2003", deletedAgain.Error!.Code);
    }

    private static void AssertBlocked<T>(Result<T> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("WX-2005", result.Error.Code);
    }

    private static void AssertEmptyPath<T>(Result<T> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("app.wechat.empty_path", result.Error.Code);
    }

    private static void AssertEmptyPackage<T>(Result<T> result)
    {
        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("app.wechat.empty_package", result.Error.Code);
    }

    /// <summary>用例宿主：真实门禁 + 固定数据根目录下的包服务，直接驱动应用层用例（不经组合根）。</summary>
    private sealed class WxUseCaseHost
    {
        public WxUseCaseHost(string workspace)
        {
            DataRoot = Path.Combine(workspace, "data", "wechat");
            var runner = new UseCaseRunner();
            var gate = new FileWeChatComplianceGate(DataRoot);
            var service = new MiniProgramPackageService(DataRoot, gate: gate);
            Consent = new ManageWeChatConsentUseCase(runner, gate);
            Import = new ImportMiniProgramPackageUseCase(runner, service);
            Unpack = new UnpackMiniProgramPackageUseCase(runner, service);
            List = new ListMiniProgramPackagesUseCase(runner, service);
            Delete = new DeleteMiniProgramPackageUseCase(runner, service);
            ListFiles = new ListMiniProgramFilesUseCase(runner, service);
            ReadFile = new ReadMiniProgramFileUseCase(runner, service);
        }

        public string DataRoot { get; }

        public ManageWeChatConsentUseCase Consent { get; }

        public ImportMiniProgramPackageUseCase Import { get; }

        public UnpackMiniProgramPackageUseCase Unpack { get; }

        public ListMiniProgramPackagesUseCase List { get; }

        public DeleteMiniProgramPackageUseCase Delete { get; }

        public ListMiniProgramFilesUseCase ListFiles { get; }

        public ReadMiniProgramFileUseCase ReadFile { get; }

        public string WritePlain(string name, params (string Name, byte[] Content)[] files)
        {
            var path = Path.Combine(Path.GetDirectoryName(DataRoot)!, name);
            File.WriteAllBytes(path, BuildPlain(files));
            return path;
        }

        private static byte[] BuildPlain((string Name, byte[] Content)[] files)
        {
            var index = new List<byte>();
            AppendInt32(index, files.Length);
            var data = new List<byte>();
            foreach (var (name, content) in files)
            {
                var nameBytes = Encoding.UTF8.GetBytes(name);
                AppendInt32(index, nameBytes.Length);
                index.AddRange(nameBytes);
                AppendInt32(index, data.Count);
                AppendInt32(index, content.Length);
                data.AddRange(content);
            }

            var result = new List<byte> { 0xBE };
            AppendInt32(result, 1);
            AppendInt32(result, index.Count);
            AppendInt32(result, data.Count);
            result.Add(0xED);
            result.AddRange(index);
            result.AddRange(data);
            return [.. result];
        }

        private static void AppendInt32(List<byte> target, int value)
        {
            Span<byte> buffer = stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(buffer, value);
            target.AddRange(buffer.ToArray());
        }
    }
}

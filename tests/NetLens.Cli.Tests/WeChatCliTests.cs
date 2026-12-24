namespace NetLens.Cli.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using NetLens.Cli.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Modules.WeChat;
using Xunit;

/// <summary>
/// 命令 <c>wx</c> 端到端测试：合规授权门控（WX-2005）、明文包导入/解包/文件清单/只读预览/删除、
/// V1MMWX 加密包 appid 缺省回退与失败恢复、覆盖保护（WX-3005）以及双语输出与用法错误。
/// </summary>
public sealed class WeChatCliTests
{
    private const string AppId = "wx0123456789abcdef";

    [Fact]
    public async Task WeChat_ConsentGate_BlocksDataUntilAcceptedAndSupportsRevoke()
    {
        using var harness = new WxHarness();
        var package = harness.Write("gate.wxapkg", BuildPlain(("app.js", Encoding.UTF8.GetBytes("console.log('hi');"))));

        var pending = await harness.RunAsync("wx", "status");
        Assert.Equal(0, pending.Exit);
        Assert.Equal(string.Empty, pending.Err);
        Assert.Contains("合规授权：未确认", pending.Out);

        // 未确认授权：导入、列表、解包等数据访问全部被门禁拒绝（WX-2005），且不落任何包记录。
        var blockedImport = await harness.RunAsync("wx", "import", package);
        Assert.Equal(1, blockedImport.Exit);
        Assert.Equal(string.Empty, blockedImport.Out);
        Assert.Contains("WX-2005", blockedImport.Err);

        var blockedList = await harness.RunAsync("wx", "list");
        Assert.Equal(1, blockedList.Exit);
        Assert.Contains("WX-2005", blockedList.Err);

        var accepted = await harness.RunAsync("wx", "consent");
        Assert.Equal(0, accepted.Exit);
        Assert.Contains("已确认授权", accepted.Out);

        var status = await harness.RunAsync("wx", "status", "--lang", "en");
        Assert.Equal(0, status.Exit);
        Assert.Contains("Consent: accepted", status.Out);
        Assert.Contains("Imported packages: 0 (0 unpacked)", status.Out);

        var revoked = await harness.RunAsync("wx", "consent", "--revoke", "--lang", "en");
        Assert.Equal(0, revoked.Exit);
        Assert.Contains("Consent revoked", revoked.Out);

        var blockedAgain = await harness.RunAsync("wx", "list");
        Assert.Equal(1, blockedAgain.Exit);
        Assert.Contains("WX-2005", blockedAgain.Err);
    }

    [Fact]
    public async Task WeChat_PlainPackage_ImportUnpackInspectAndDelete()
    {
        using var harness = new WxHarness();
        Assert.Equal(0, (await harness.RunAsync("wx", "consent")).Exit);
        var appJs = Encoding.UTF8.GetBytes("console.log('hi');");
        var binary = new byte[] { 0xFF, 0xFE, 0x00, 0x01 };
        var package = harness.Write("plain.wxapkg", BuildPlain(("app.js", appJs), ("data.bin", binary)));
        var packageId = PackageIdFor(package);

        // 导入不存在的文件：WX-2003，且不产生包记录。
        var missing = await harness.RunAsync("wx", "import", harness.File("missing.wxapkg"));
        Assert.Equal(1, missing.Exit);
        Assert.Contains("WX-2003", missing.Err);
        Assert.Contains("尚未导入任何小程序包", (await harness.RunAsync("wx", "list")).Out);

        var imported = await harness.RunAsync("wx", "import", package);
        Assert.Equal(0, imported.Exit);
        Assert.Contains($"已导入包 {packageId}", imported.Out);
        Assert.Contains("PlainWxapkg", imported.Out);
        Assert.Contains("Discovered", imported.Out);

        var listed = await harness.RunAsync("wx", "list", "--lang", "en");
        Assert.Equal(0, listed.Exit);
        Assert.Contains("ID", listed.Out);
        Assert.Contains(packageId, listed.Out);
        Assert.Contains("plain", listed.Out);
        Assert.Contains("Discovered", listed.Out);
        Assert.Contains("1 package(s).", listed.Out);

        // 未解包时无法查看产物清单（WX-2003）。
        var filesBefore = await harness.RunAsync("wx", "files", packageId);
        Assert.Equal(1, filesBefore.Exit);
        Assert.Contains("WX-2003", filesBefore.Err);

        var unpacked = await harness.RunAsync("wx", "unpack", packageId);
        Assert.Equal(0, unpacked.Exit);
        Assert.Contains($"已解包 {packageId}：2 个文件", unpacked.Out);
        Assert.Contains($"（{appJs.Length + binary.Length} 字节，已解密：否）", unpacked.Out);
        Assert.Contains("清单：", unpacked.Out);
        Assert.True(File.Exists(harness.Artifact(packageId, "manifest.json")));

        var files = await harness.RunAsync("wx", "files", packageId, "--lang", "en");
        Assert.Equal(0, files.Exit);
        Assert.Contains("Path", files.Out);
        Assert.Contains("Type", files.Out);
        Assert.Contains("app.js", files.Out);
        Assert.Contains("JavaScript", files.Out);
        Assert.Contains("data.bin", files.Out);
        Assert.Contains("2 file(s).", files.Out);

        var text = await harness.RunAsync("wx", "cat", packageId, "--file", "app.js");
        Assert.Equal(0, text.Exit);
        Assert.Contains("console.log('hi');", text.Out);
        Assert.DoesNotContain("已截断", text.Out);

        var truncated = await harness.RunAsync("wx", "cat", packageId, "--file", "app.js", "--max", "5");
        Assert.Equal(0, truncated.Exit);
        Assert.Contains("conso", truncated.Out);
        Assert.DoesNotContain("console.log", truncated.Out);
        Assert.Contains("已截断：仅显示前 5 个字符。", truncated.Out);

        var binaryOut = await harness.RunAsync("wx", "cat", packageId, "--file", "data.bin");
        Assert.Equal(0, binaryOut.Exit);
        Assert.Contains($"二进制文件：data.bin（{binary.Length} 字节", binaryOut.Out);

        // 路径穿越与未登记文件：分别按 WX-3004 / WX-2003 拒绝，不读取产物目录之外的任何内容。
        var traversal = await harness.RunAsync("wx", "cat", packageId, "--file", "../evil.js");
        Assert.Equal(1, traversal.Exit);
        Assert.Contains("WX-3004", traversal.Err);

        var unknownFile = await harness.RunAsync("wx", "cat", packageId, "--file", "missing.js");
        Assert.Equal(1, unknownFile.Exit);
        Assert.Contains("WX-2003", unknownFile.Err);

        // 用法错误：缺少目标、缺少 --file、--max 非正数或超上限，统一退出码 2。
        var missingTarget = await harness.RunAsync("wx", "unpack");
        Assert.Equal(2, missingTarget.Exit);
        Assert.Contains("用法错误", missingTarget.Err);

        var missingFile = await harness.RunAsync("wx", "cat", packageId);
        Assert.Equal(2, missingFile.Exit);
        Assert.Contains("wx cat 需要与 --file <路径> 一起使用。", missingFile.Err);

        var nonPositive = await harness.RunAsync("wx", "cat", packageId, "--file", "app.js", "--max", "0");
        Assert.Equal(2, nonPositive.Exit);
        Assert.Contains("--max 需要正整数。", nonPositive.Err);

        var tooLarge = await harness.RunAsync("wx", "cat", packageId, "--file", "app.js", "--max", "5000000");
        Assert.Equal(2, tooLarge.Exit);
        Assert.Contains("--max 需要介于 1 到 4194304 之间。", tooLarge.Err);

        var unknownAction = await harness.RunAsync("wx", "bogus");
        Assert.Equal(2, unknownAction.Exit);
        Assert.Contains("用法错误", unknownAction.Err);
        Assert.Contains("status, consent, list, import, unpack, delete, files, cat", unknownAction.Err);

        // 删除级联清理记录与解包产物；重复删除按 WX-2003 报错。
        var deleted = await harness.RunAsync("wx", "delete", packageId);
        Assert.Equal(0, deleted.Exit);
        Assert.Contains($"已删除包 {packageId}", deleted.Out);
        Assert.False(Directory.Exists(harness.DataRootPath("packages", packageId)));
        Assert.Contains("尚未导入任何小程序包", (await harness.RunAsync("wx", "list")).Out);

        var deletedAgain = await harness.RunAsync("wx", "delete", packageId);
        Assert.Equal(1, deletedAgain.Exit);
        Assert.Contains("WX-2003", deletedAgain.Err);
    }

    [Fact]
    public async Task WeChat_EncryptedPackage_UsesStoredAppIdFallbackAndReportsFailures()
    {
        using var harness = new WxHarness();
        Assert.Equal(0, (await harness.RunAsync("wx", "consent")).Exit);

        // 1) 导入时登记 appid，解包时缺省沿用（无需重复输入）。
        var fallbackPath = harness.Write(
            "fallback.wxapkg",
            V1MmwxDecryptor.EncryptForTesting(BuildEncryptablePlain(("app.js", Encoding.UTF8.GetBytes("console.log(1);"))), AppId));
        var fallbackId = PackageIdFor(fallbackPath);
        var fallbackImport = await harness.RunAsync("wx", "import", fallbackPath, "--appid", AppId);
        Assert.Equal(0, fallbackImport.Exit);
        Assert.Contains("V1Mmwx", fallbackImport.Out);

        var fallbackUnpack = await harness.RunAsync("wx", "unpack", fallbackId);
        Assert.Equal(0, fallbackUnpack.Exit);
        Assert.Contains("已解密：是", fallbackUnpack.Out);
        Assert.Contains("2 个文件", fallbackUnpack.Out);

        // 产物目录已存在且未指定 --overwrite：WX-3005；显式覆盖后成功。
        var exists = await harness.RunAsync("wx", "unpack", fallbackId);
        Assert.Equal(1, exists.Exit);
        Assert.Contains("WX-3005", exists.Err);

        var overwritten = await harness.RunAsync("wx", "unpack", fallbackId, "--overwrite");
        Assert.Equal(0, overwritten.Exit);
        Assert.Contains("已解密：是", overwritten.Out);

        // 2) 未登记 appid 的加密包：解包失败为 WX-3002，包状态记为 Failed；补 appid 后恢复成功。
        var noIdPath = harness.Write(
            "noid.wxapkg",
            V1MmwxDecryptor.EncryptForTesting(BuildEncryptablePlain(("index.js", Encoding.UTF8.GetBytes("console.log(2);"))), AppId));
        var noId = PackageIdFor(noIdPath);
        Assert.Equal(0, (await harness.RunAsync("wx", "import", noIdPath)).Exit);

        var failed = await harness.RunAsync("wx", "unpack", noId);
        Assert.Equal(1, failed.Exit);
        Assert.Contains("WX-3002", failed.Err);
        var failedList = await harness.RunAsync("wx", "list");
        Assert.Contains("Failed", failedList.Out);
        Assert.Contains("WX-3002", failedList.Out);

        var recovered = await harness.RunAsync("wx", "unpack", noId, "--appid", AppId, "--overwrite");
        Assert.Equal(0, recovered.Exit);
        Assert.Contains("已解密：是", recovered.Out);

        var status = await harness.RunAsync("wx", "status");
        Assert.Equal(0, status.Exit);
        Assert.Contains("已导入包：2（已解包 2）", status.Out);

        // 文件内容在解密后仍可读（严格 UTF-8 文本）。
        var content = await harness.RunAsync("wx", "cat", noId, "--file", "index.js");
        Assert.Equal(0, content.Exit);
        Assert.Contains("console.log(2);", content.Out);
    }

    [Fact]
    public async Task WeChat_Help_DescribesActionsAndOptionsInBothLanguages()
    {
        using var harness = new WxHarness();

        var zh = await harness.RunAsync("help", "wx");
        Assert.Equal(0, zh.Exit);
        Assert.Contains("微信与小程序包管理", zh.Out);
        Assert.Contains("--appid <id>", zh.Out);
        Assert.Contains("--overwrite", zh.Out);
        Assert.Contains("--revoke", zh.Out);
        Assert.Contains("--file <path>", zh.Out);
        Assert.Contains("--max <N>", zh.Out);

        var en = await harness.RunAsync("help", "wx", "--lang", "en");
        Assert.Equal(0, en.Exit);
        Assert.Contains("WeChat & mini-program package management", en.Out);
        Assert.Contains("--appid <id>", en.Out);
        Assert.Contains("--max <N>", en.Out);

        // 唯一前缀 wx 可正常解析到本命令。
        var abbrev = await harness.RunAsync("wx", "status", "--lang", "en");
        Assert.Equal(0, abbrev.Exit);
        Assert.Contains("Consent: not accepted", abbrev.Out);
    }

    private static string PackageIdFor(string path) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(path))))[..16];

    private static byte[] BuildPlain(params (string Name, byte[] Content)[] files)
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

    /// <summary>补足超过 1023 字节的填充文件，使 V1MMWX 夹具同时覆盖 AES 头与 XOR 尾部。</summary>
    private static byte[] BuildEncryptablePlain(params (string Name, byte[] Content)[] files)
    {
        var all = new List<(string Name, byte[] Content)>(files) { ("static/filler.bin", new byte[1200]) };
        return BuildPlain([.. all]);
    }

    private static void AppendInt32(List<byte> target, int value)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, value);
        target.AddRange(buffer.ToArray());
    }

    /// <summary>独立临时目录的 CLI 测试夹具（每次调用重建组合根，模拟多进程共享同一数据目录）。</summary>
    private sealed class WxHarness : IDisposable
    {
        public WxHarness()
        {
            Root = Path.Combine(Path.GetTempPath(), "netlens-wx-cli-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Root);
            DbPath = Path.Combine(Root, "netlens.db");
        }

        public string Root { get; }

        public string DbPath { get; }

        private string DataRoot => Path.Combine(Root, "data", "wechat");

        public string File(string name) => Path.Combine(Root, name);

        public string DataRootPath(params string[] parts) => Path.Combine([DataRoot, .. parts]);

        public string Artifact(string packageId, string relativePath) =>
            Path.Combine(DataRoot, "packages", packageId, relativePath);

        public string Write(string name, byte[] bytes)
        {
            var path = File(name);
            System.IO.File.WriteAllBytes(path, bytes);
            return path;
        }

        public async Task<(int Exit, string Out, string Err)> RunAsync(params string[] args)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var exit = await CliRunner.RunAsync(
                args,
                output,
                error,
                applyEncoding: null,
                autoEncoding: null,
                buildGraph: databasePath => CliComposition.Build(databasePath ?? DbPath, new NoNetwork()),
                environmentLanguage: null,
                ct: TestContext.Current.CancellationToken);
            return (exit, output.ToString(), error.ToString());
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // SQLite 文件句柄偶发延迟释放时忽略清理失败（临时目录）。
            }
        }
    }

    /// <summary>wx 命令不触达实时抓包，注入空接口提供者避免依赖本机 Npcap。</summary>
    private sealed class NoNetwork : INetworkInterfaceProvider
    {
        public IReadOnlyList<NetworkInterfaceInfo> GetInterfaces() => [];

        public IReadOnlyList<IPAddress> GetLocalAddresses(string? ifaceId) => [];

        public string? DetectPrimaryInterface() => null;
    }
}

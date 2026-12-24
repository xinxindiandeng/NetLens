namespace NetLens.WeChat.Tests;

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NetLens.Kernel.WeChat;
using NetLens.Modules.WeChat;
using Xunit;

/// <summary>合成夹具：明文 <c>wxapkg</c> 构造器（头 + 索引 + 数据区）。</summary>
internal static class WxapkgFixture
{
    public const string AppId = "wx0123456789abcdef";

    /// <summary>构造明文包。</summary>
    public static byte[] BuildPlain(params (string Name, byte[] Content)[] files)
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

    /// <summary>构造长度超过 1023 字节的明文包（可被 <see cref="V1MmwxDecryptor.EncryptForTesting"/> 加密）。</summary>
    public static byte[] BuildEncryptablePlain(params (string Name, byte[] Content)[] files)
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
}

/// <summary>临时工作目录（测试结束自动清理）。</summary>
internal sealed class TempRoot : IDisposable
{
    public TempRoot()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "netlens-wechat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
        catch (IOException)
        {
        }
    }
}

/// <summary>P0 主链：明文/加密解包往返、恶意路径拒绝、清单 sha256。</summary>
public sealed class WxapkgHandlerTests
{
    private static readonly (string Name, byte[] Content)[] Files =
    [
        ("app.js", "console.log('hi')"u8.ToArray()),
        ("pages/index/index.wxml", "<view>hello</view>"u8.ToArray()),
        // 真实 V1MMWX 只加密前 1023 字节，夹具需超过该长度才能覆盖「头部 + XOR 尾部」两条路径。
        ("static/filler.bin", new byte[1500]),
    ];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Unpack_RoundTripsFilesAndManifest(bool encrypted)
    {
        using var root = new TempRoot();
        var plain = WxapkgFixture.BuildPlain(Files);
        var source = encrypted
            ? Write(root.File("pkg.wxapkg"), V1MmwxDecryptor.EncryptForTesting(plain, WxapkgFixture.AppId))
            : Write(root.File("pkg.wxapkg"), plain);
        var handler = new WxapkgFormatHandler();
        var head = File.ReadAllBytes(source).AsSpan(0, 14);
        Assert.Equal(encrypted ? WxapkgFormatKind.V1Mmwx : WxapkgFormatKind.PlainWxapkg, handler.Detect(head, source));

        var result = await handler.UnpackAsync(
            source,
            root.File("out"),
            "pkg",
            new UnpackOptions(AppId: WxapkgFixture.AppId),
            profile: null,
            CancellationToken.None);

        Assert.Equal(Files.Length, result.FileCount);
        Assert.Equal(encrypted, result.Decrypted);
        foreach (var (name, content) in Files)
        {
            Assert.Equal(content, await File.ReadAllBytesAsync(Path.Combine(result.OutputDir, name), TestContext.Current.CancellationToken));
        }

        using var manifest = JsonDocument.Parse(await File.ReadAllTextAsync(result.ManifestPath, TestContext.Current.CancellationToken));
        var listed = manifest.RootElement.GetProperty("files").EnumerateArray()
            .ToDictionary(item => item.GetProperty("path").GetString()!, item => item.GetProperty("sha256").GetString());
        foreach (var (name, content) in Files)
        {
            Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(content)), listed[name]);
        }
    }

    [Fact]
    public async Task Unpack_WrongAppId_ReturnsWx3002AndLeavesNoOutput()
    {
        using var root = new TempRoot();
        var source = Write(root.File("enc.wxapkg"), V1MmwxDecryptor.EncryptForTesting(WxapkgFixture.BuildPlain(Files), WxapkgFixture.AppId));
        var handler = new WxapkgFormatHandler();

        var error = await Assert.ThrowsAsync<WxapkgException>(() => handler.UnpackAsync(
            source,
            root.File("out"),
            "pkg",
            new UnpackOptions(AppId: "wxffffffffffffffff"),
            profile: null,
            CancellationToken.None));

        Assert.Equal("WX-3002", error.Code);
        Assert.False(Directory.Exists(root.File("out")));
        Assert.False(Directory.Exists(root.File("out") + ".tmp"));
    }

    [Fact]
    public async Task Unpack_PathTraversal_RejectedWithWx3004()
    {
        using var root = new TempRoot();
        var source = Write(root.File("evil.wxapkg"), WxapkgFixture.BuildPlain(("../evil.js", "x"u8.ToArray())));
        var handler = new WxapkgFormatHandler();

        var error = await Assert.ThrowsAsync<WxapkgException>(() => handler.UnpackAsync(
            source,
            root.File("out"),
            "pkg",
            new UnpackOptions(),
            profile: null,
            CancellationToken.None));

        Assert.Equal("WX-3004", error.Code);
        Assert.False(File.Exists(root.File("evil.js")));
        Assert.False(Directory.Exists(root.File("out")));
    }

    [Fact]
    public void Reader_DuplicateEntry_Rejected()
    {
        var plain = WxapkgFixture.BuildPlain(("a.js", "1"u8.ToArray()), ("a.js", "2"u8.ToArray()));
        var error = Assert.Throws<WxapkgException>(() => WxapkgReader.Read(plain, new UnpackOptions()));
        Assert.Equal("WX-3003", error.Code);
    }

    [Theory]
    [InlineData("/etc/passwd")]
    [InlineData("C:/Windows/evil.js")]
    [InlineData("a/./b.js")]
    [InlineData("CON.js")]
    [InlineData("a.js ")]
    [InlineData("")]
    public void PathGuard_RejectsUnsafeNames(string name)
    {
        var error = Assert.Throws<WxapkgException>(() => PackagePathGuard.Normalize(name));
        Assert.Equal("WX-3004", error.Code);
    }

    [Fact]
    public void Profiles_BuiltInPassValidation()
    {
        Assert.Empty(WxapkgFormatProfiles.Validate(WxapkgFormatProfiles.V1Mmwx));
        Assert.Empty(WxapkgFormatProfiles.Validate(WxapkgFormatProfiles.Plain));
        Assert.NotEmpty(WxapkgFormatProfiles.Validate(WxapkgFormatProfiles.V1Mmwx with { Iv = "short" }));
    }

    [Fact]
    public async Task Unpack_UnknownProfileId_RejectedWithWx3003()
    {
        using var root = new TempRoot();
        var source = Write(root.File("pkg.wxapkg"), WxapkgFixture.BuildPlain(Files));
        var handler = new WxapkgFormatHandler();

        var error = await Assert.ThrowsAsync<WxapkgException>(() => handler.UnpackAsync(
            source,
            root.File("out"),
            "pkg",
            new UnpackOptions(ProfileId: "v9-unknown"),
            profile: null,
            CancellationToken.None));

        Assert.Equal("WX-3003", error.Code);
    }

    [Fact]
    public async Task Unpack_WithExplicitPlainProfile_Succeeds()
    {
        using var root = new TempRoot();
        var source = Write(root.File("pkg.wxapkg"), WxapkgFixture.BuildPlain(Files));
        var handler = new WxapkgFormatHandler();

        var result = await handler.UnpackAsync(
            source,
            root.File("out"),
            "pkg",
            new UnpackOptions(ProfileId: "plain-wxapkg-v1"),
            profile: null,
            CancellationToken.None);

        Assert.Equal(Files.Length, result.FileCount);
        Assert.False(result.Decrypted);
    }

    private static string Write(string path, byte[] bytes)
    {
        File.WriteAllBytes(path, bytes);
        return path;
    }
}

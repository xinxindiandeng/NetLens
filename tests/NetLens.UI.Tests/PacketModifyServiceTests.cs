namespace NetLens.UI.Tests;

using NetLens.Kernel.Models;
using NetLens.Services.Modification;
using NetLens.UI.Services;
using Xunit;

public sealed class PacketModifyServiceTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData(null, "")]
    [InlineData("47 45 54 20", "47455420")]
    [InlineData("47:45:54", "474554")]
    [InlineData("47-45-54\n20", "47455420")]
    [InlineData("4a 4B", "4a4B")]
    [InlineData("zz", "")]
    public void CompactHex_KeepsOnlyHexDigits(string? input, string expected)
    {
        Assert.Equal(expected, PacketModifyService.CompactHex(input));
    }

    [Theory]
    [InlineData("54", 54)]
    [InlineData("0", 0)]
    [InlineData(" 12 ", 12)]
    [InlineData("0x36", 54)]
    [InlineData("0X36", 54)]
    [InlineData("0xff", 255)]
    public void TryParseOffset_AcceptsDecimalAndHex(string text, int expected)
    {
        Assert.True(PacketModifyService.TryParseOffset(text, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("0x")]
    [InlineData("0xzz")]
    [InlineData("1.5")]
    public void TryParseOffset_RejectsInvalid(string? text)
    {
        Assert.False(PacketModifyService.TryParseOffset(text, out _));
    }

    [Fact]
    public async Task Build_ResolvesPacketModifyService_AndExposesItOnUiServices()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(root, "netlens.db"));
            var service = graph.Get<PacketModifyService>();
            Assert.NotNull(service);
            Assert.Same(service, graph.Get<UiServices>().Modify);

            var missing = await service.LoadSourceAsync(987654321, ct);
            Assert.False(missing.IsSuccess);

            var verify = await service.VerifyRecaptureAsync(Guid.NewGuid(), 987654321, DateTimeOffset.UtcNow.AddMinutes(-1), ct);
            Assert.Empty(verify.Hits);
            Assert.Equal(0, verify.LinkCount);
            Assert.Equal(ModificationStage.Sent, verify.Stage);
            Assert.Equal(0, verify.ActiveWatches);
            Assert.False(string.IsNullOrEmpty(verify.Note));

            // 会话模式查询：不存在的会话返回 null（对话框据此不做“回抓不适用”提示，未知按通用说明处理）。
            Assert.Null(await service.GetSessionModeAsync(987654321, ct));
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // 临时目录清理失败不影响测试结论。
            }
        }
    }
}

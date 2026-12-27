namespace NetLens.UI.Tests;

using NetLens.UI;
using Xunit;

/// <summary>解码器视图模型（UI 规范 §26.4.12）：清单加载、解码 / 编码往返、非法输入中文原因、刷新与清空。</summary>
public sealed class DecoderViewModelTests
{
    [Fact]
    public async Task Decoder_LoadsBuiltInCatalog_AndRoundTrips()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var decoder = graph.Get<DecoderViewModel>();
            await decoder.LoadAsync(ct);

            Assert.Equal(8, decoder.Decoders.Count);
            Assert.Equal("base64", decoder.SelectedDecoder?.Id);
            Assert.True(decoder.CanDecode);
            Assert.True(decoder.CanEncode);
            Assert.False(string.IsNullOrWhiteSpace(decoder.SelectedDescription));
            Assert.Contains("8 个内置解码器", decoder.StatusText, StringComparison.Ordinal);

            // Base64 编码 → 解码往返
            decoder.Input = "你好 NetLens";
            await decoder.EncodeAsync(ct);
            Assert.Contains("Base64」编码完成", decoder.StatusText, StringComparison.Ordinal);
            var encoded = decoder.Output;
            decoder.Input = encoded;
            await decoder.DecodeAsync(ct);
            Assert.Equal("你好 NetLens", decoder.Output);

            // Hex 编码 → 解码往返
            decoder.SelectedDecoder = decoder.Decoders.First(item => item.Id == "hex");
            decoder.Input = "Hello";
            await decoder.EncodeAsync(ct);
            Assert.Equal("48 65 6C 6C 6F", decoder.Output);
            decoder.Input = decoder.Output;
            await decoder.DecodeAsync(ct);
            Assert.Equal("Hello", decoder.Output);

            // 字符集检测（charset）：Hex → 按检测结果解码
            decoder.SelectedDecoder = decoder.Decoders.First(item => item.Id == "charset");
            Assert.False(decoder.CanEncode);
            decoder.Input = "EF BB BF E4 BD A0 E5 A5 BD";
            await decoder.DecodeAsync(ct);
            Assert.Equal("UTF-8（含 BOM） · 你好", decoder.Output);
            Assert.Contains("字符集检测」解码完成", decoder.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Decoder_InvalidInput_ReportsChineseReason_AndGuardsNoSelection()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var decoder = graph.Get<DecoderViewModel>();
            await decoder.LoadAsync(ct);

            // 非法 Base64：给出中文原因与出错位置，输出保持不变
            var initialOutput = decoder.Output;
            decoder.Input = "!!!";
            await decoder.DecodeAsync(ct);
            Assert.Contains("失败：", decoder.StatusText, StringComparison.Ordinal);
            Assert.Contains("第 1 个字符", decoder.StatusText, StringComparison.Ordinal);
            Assert.Equal(initialOutput, decoder.Output);

            // 未选择解码器
            decoder.SelectedDecoder = null;
            Assert.False(decoder.CanDecode);
            Assert.False(decoder.CanEncode);
            await decoder.DecodeAsync(ct);
            Assert.Contains("请先选择解码器", decoder.StatusText, StringComparison.Ordinal);

            // 清空不保留输入内容
            decoder.SelectedDecoder = decoder.Decoders.First(item => item.Id == "base64");
            decoder.Input = "SGVsbG8=";
            await decoder.DecodeAsync(ct);
            Assert.Equal("Hello", decoder.Output);
            decoder.Clear();
            Assert.Equal(string.Empty, decoder.Input);
            Assert.Equal(string.Empty, decoder.Output);
            Assert.Equal("已清空", decoder.StatusText);

            // 刷新重新加载清单
            await decoder.RefreshAsync(ct);
            Assert.Equal(8, decoder.Decoders.Count);
            Assert.NotNull(decoder.SelectedDecoder);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), $"netlens-ui-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTempDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论（SQLite 连接可能延迟释放）。
        }
    }
}

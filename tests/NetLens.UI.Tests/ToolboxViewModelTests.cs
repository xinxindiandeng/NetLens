namespace NetLens.UI.Tests;

using System.Buffers.Binary;
using NetLens.Services.Toolbox;
using NetLens.UI;
using Xunit;

/// <summary>工具箱视图模型（TUL-1001）：清单加载、带入当前包、执行已实现工具、规划中工具不可执行。</summary>
public sealed class ToolboxViewModelTests
{
    [Fact]
    public async Task Toolbox_LoadsCatalog_AndRunsImplementedTool()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "sample.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(BuildFrame()));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var shell = graph.Get<ShellViewModel>();
            await shell.LoadAsync(ct);

            var toolbox = shell.Toolbox;
            Assert.Equal(ProtocolToolCatalog.All.Count, toolbox.Tools.Count);
            Assert.Equal(ProtocolToolCatalog.All.Count(tool => tool.Implemented), toolbox.Tools.Count(tool => tool.Implemented));
            Assert.True(toolbox.CanRun);

            // 导入后把首包原始字节带进输入框
            shell.Library.ImportPath = pcapPath;
            await shell.Library.ImportAsync(ct);
            var packetId = shell.Library.Packets[0].Id;
            Assert.True(await toolbox.LoadPacketHexAsync(packetId, ct));
            Assert.Contains("45 00", toolbox.Input, StringComparison.Ordinal);

            // IPv4 头解析：夹具头部校验和正确（带入的是整帧，这里手填 IP 头）
            toolbox.SelectedTool = toolbox.Tools.First(tool => tool.Id == "ipv4");
            toolbox.Input = "4500003C1C46400040069B22C0A80101C0A80102";
            await toolbox.RunAsync(ct);
            Assert.Contains("TTL：64", toolbox.Output, StringComparison.Ordinal);

            // 校验和工具：整帧 Hex 也能直接算反码和
            toolbox.SelectedTool = toolbox.Tools.First(tool => tool.Id == "checksum");
            Assert.True(await toolbox.LoadPacketHexAsync(packetId, ct));
            await toolbox.RunAsync(ct);
            Assert.Contains("反码和校验：0x", toolbox.Output, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Toolbox_AllToolsImplemented_AndInvalidInputIsReadable()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var toolbox = graph.Get<ToolboxViewModel>();
            await toolbox.LoadAsync(ct);

            Assert.Equal(37, toolbox.Tools.Count);
            Assert.All(toolbox.Tools, tool => Assert.True(tool.Implemented));

            // 新增分析类工具（DoH 构造）经视图模型可执行
            toolbox.SelectedTool = toolbox.Tools.First(tool => tool.Id == "doh");
            toolbox.Input = "example.com";
            await toolbox.RunAsync(ct);
            Assert.Contains("dns-query?dns=", toolbox.Output, StringComparison.Ordinal);

            // 没有选中工具 / 非法输入都要给出中文原因
            toolbox.SelectedTool = null;
            await toolbox.RunAsync(ct);
            Assert.Contains("请先选择工具", toolbox.StatusText, StringComparison.Ordinal);

            toolbox.SelectedTool = toolbox.Tools.First(tool => tool.Id == "arp");
            toolbox.Input = "zz";
            await toolbox.RunAsync(ct);
            Assert.Contains("非十六进制", toolbox.StatusText, StringComparison.Ordinal);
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

    private static byte[] BuildPcap(byte[] frame)
    {
        var bytes = new byte[24 + 16 + frame.Length];
        var span = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0xA1B2C3D4u);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], 4);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 262144);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], 1_700_000_000);
        BinaryPrimitives.WriteUInt32LittleEndian(span[32..], (uint)frame.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[36..], (uint)frame.Length);
        frame.CopyTo(span[40..]);
        return bytes;
    }

    /// <summary>最小以太网 + IPv4 帧（头校验和 0x9B22），供「带入当前包」与 ipv4 工具复用。</summary>
    private static byte[] BuildFrame()
    {
        var ip = Convert.FromHexString("4500003C1C46400040069B22C0A80101C0A80102");
        var frame = new byte[14 + ip.Length];
        new byte[] { 0x02, 0, 0, 0, 0, 2 }.CopyTo(frame, 0);
        new byte[] { 0x02, 0, 0, 0, 0, 1 }.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), 0x0800);
        ip.CopyTo(frame, 14);
        return frame;
    }
}

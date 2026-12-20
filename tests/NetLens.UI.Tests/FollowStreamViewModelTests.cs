namespace NetLens.UI.Tests;

using System.Buffers.Binary;
using System.Text;
using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>追踪流视图模型测试（列出流、文本/Hex 追踪、无会话/无流错误路径、摘要格式化）。</summary>
public sealed class FollowStreamViewModelTests
{
    [Fact]
    public async Task FollowStream_LoadFlowsFollowTextAndHex_UpdatesStateAndNotifies()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "follow.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(HttpGetFrame()));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var library = graph.Get<MainViewModel>();
            library.ImportPath = pcapPath;
            await library.ImportAsync(ct);
            Assert.Equal(1, library.CurrentSessionId);
            var sessionId = library.CurrentSessionId!.Value;

            var follow = graph.Get<FollowStreamViewModel>();
            var changed = new List<string?>();
            follow.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

            await follow.LoadFlowsAsync(sessionId, ct);
            Assert.Equal(sessionId, follow.SessionId);
            Assert.Contains(nameof(FollowStreamViewModel.SessionId), changed);
            var flow = Assert.Single(follow.Flows);
            Assert.Same(flow, follow.SelectedFlow);
            Assert.Contains("条流", follow.StatusText, StringComparison.Ordinal);
            Assert.Contains("#", follow.SelectedSummary, StringComparison.Ordinal);

            await follow.FollowSelectedAsync(ct);
            Assert.Contains("GET /index.html HTTP/1.1", follow.StreamText, StringComparison.Ordinal);
            Assert.Contains("流 #", follow.StatusText, StringComparison.Ordinal);
            Assert.Contains("正向", follow.StatusText, StringComparison.Ordinal);
            Assert.Contains("反向", follow.StatusText, StringComparison.Ordinal);
            Assert.Contains("缺口", follow.StatusText, StringComparison.Ordinal);

            changed.Clear();
            follow.HexMode = true;
            Assert.Contains(nameof(FollowStreamViewModel.HexMode), changed);
            await follow.FollowSelectedAsync(ct);
            Assert.Contains("47 45 54 20 2f", follow.StreamText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task FollowStream_WithoutSessionOrFlows_ReportsActionableStatus()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "empty.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap());
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var library = graph.Get<MainViewModel>();
            library.ImportPath = pcapPath;
            await library.ImportAsync(ct);
            Assert.NotNull(library.CurrentSessionId);
            var sessionId = library.CurrentSessionId!.Value;

            var follow = graph.Get<FollowStreamViewModel>();
            await follow.FollowSelectedAsync(ct);
            Assert.Contains("尚未加载会话", follow.StatusText, StringComparison.Ordinal);

            await follow.LoadFlowsAsync(sessionId, ct);
            Assert.Equal(sessionId, follow.SessionId);
            Assert.Empty(follow.Flows);
            Assert.Null(follow.SelectedFlow);
            Assert.Contains("没有可追踪的流", follow.StatusText, StringComparison.Ordinal);

            await follow.FollowSelectedAsync(ct);
            Assert.Contains("请先选择一条流", follow.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public void FormatFlow_ShowsIdKeyApplicationAndCounts()
    {
        var now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var flow = new FlowSummaryDto(7, "tcp 10.0.0.1:12345 -> 10.0.0.2:80", ProtocolId.Http1, 3, 512, now, now);
        var text = FollowStreamViewModel.FormatFlow(flow);
        Assert.Contains("#7", text, StringComparison.Ordinal);
        Assert.Contains("tcp 10.0.0.1:12345 -> 10.0.0.2:80", text, StringComparison.Ordinal);
        Assert.Contains("HTTP/1.1", text, StringComparison.Ordinal);
        Assert.Contains("3 包 / 512 B", text, StringComparison.Ordinal);

        var unknown = flow with { Application = ProtocolId.Unknown };
        Assert.Contains("未知", FollowStreamViewModel.FormatFlow(unknown), StringComparison.Ordinal);
        Assert.Throws<ArgumentNullException>(() => FollowStreamViewModel.FormatFlow(null!));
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

    private static byte[] BuildPcap(params byte[][] frames)
    {
        var total = 24 + frames.Sum(frame => 16 + frame.Length);
        var bytes = new byte[total];
        var span = bytes.AsSpan();
        BinaryPrimitives.WriteUInt32LittleEndian(span, 0xA1B2C3D4u);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], 2);
        BinaryPrimitives.WriteUInt16LittleEndian(span[6..], 4);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 262144);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], 1);
        var offset = 24;
        var seconds = 1_700_000_000u;
        foreach (var frame in frames)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[offset..], seconds++);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(offset + 4)..], 0);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(offset + 8)..], (uint)frame.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(offset + 12)..], (uint)frame.Length);
            frame.CopyTo(span[(offset + 16)..]);
            offset += 16 + frame.Length;
        }

        return bytes;
    }

    private static byte[] HttpGetFrame()
    {
        var http = Encoding.ASCII.GetBytes("GET /index.html HTTP/1.1\r\nHost: example.com\r\n\r\n");
        var tcp = new byte[20 + http.Length];
        BinaryPrimitives.WriteUInt16BigEndian(tcp, 12345);
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(2), 80);
        BinaryPrimitives.WriteUInt32BigEndian(tcp.AsSpan(4), 1000);
        tcp[12] = 0x50;
        tcp[13] = 0x18;
        BinaryPrimitives.WriteUInt16BigEndian(tcp.AsSpan(14), 65535);
        http.CopyTo(tcp, 20);

        var ip = new byte[20 + tcp.Length];
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip.AsSpan(2), (ushort)ip.Length);
        ip[8] = 64;
        ip[9] = 6;
        new byte[] { 10, 0, 0, 1 }.CopyTo(ip, 12);
        new byte[] { 10, 0, 0, 2 }.CopyTo(ip, 16);
        tcp.CopyTo(ip, 20);

        var frame = new byte[14 + ip.Length];
        new byte[] { 0x02, 0, 0, 0, 0, 2 }.CopyTo(frame, 0);
        new byte[] { 0x02, 0, 0, 0, 0, 1 }.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), 0x0800);
        ip.CopyTo(frame, 14);
        return frame;
    }
}

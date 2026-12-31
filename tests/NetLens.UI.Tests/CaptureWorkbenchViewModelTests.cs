namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
using NetLens.Kernel.Models;
using NetLens.UI;
using NetLens.UI.Services;
using Xunit;

/// <summary>网卡工作台视图模型：数据包表「操作 · 会话」跳转与手动切换视图清除高亮。</summary>
public sealed class CaptureWorkbenchViewModelTests
{
    [Fact]
    public void OpenFlow_SwitchesToAllFlows_AndStoresPacketFlowKey()
    {
        var temp = Path.Combine(Path.GetTempPath(), "netlens-wb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var capture = graph.Get<CaptureViewModel>();
            var tcp = Packet(1, "tcp 10.0.0.1:1234 -> 10.0.0.2:80");
            var udp = Packet(2, "udp 10.0.0.1:5353 -> 10.0.0.3:53");
            capture.Packets.Add(tcp);
            capture.Packets.Add(udp);
            capture.Packets.Flush();

            using var vm = new CaptureWorkbenchViewModel(capture, new ImmediateDispatcher());
            vm.SelectView("packet", "all");
            Assert.True(vm.IsPacketView);
            Assert.Equal(2, vm.PacketRows.Count);
            Assert.Null(vm.FlowFocusKey);

            vm.OpenFlow(tcp);

            Assert.Equal("flow", vm.View);
            Assert.Equal("all", vm.Tab);
            Assert.True(vm.IsFlowView);
            Assert.Equal(TrafficAnalysis.FlowKeyOf(tcp), vm.FlowFocusKey);
            Assert.Contains(vm.FlowRows, row => string.Equals(row.Key, vm.FlowFocusKey, StringComparison.Ordinal));

            vm.SelectView("packet", "all");
            Assert.Null(vm.FlowFocusKey);
            Assert.True(vm.IsPacketView);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void Refresh_ProjectsOnlyCurrentPage_AndCountsSinglePass()
    {
        var temp = Path.Combine(Path.GetTempPath(), "netlens-wb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var capture = graph.Get<CaptureViewModel>();
            for (var i = 1; i <= 450; i++)
            {
                capture.Packets.Add(Packet(i, i % 2 == 0 ? "tcp 10.0.0.1:1234 -> 10.0.0.2:80" : "udp 10.0.0.1:5353 -> 10.0.0.3:53"));
            }

            capture.Packets.Flush();
            using var vm = new CaptureWorkbenchViewModel(capture, new ImmediateDispatcher());

            Assert.Equal(450, vm.DisplayedCount);
            Assert.Equal(200, vm.PacketRows.Count);
            Assert.Equal(1, vm.PacketRows[0].Packet.Sequence);
            Assert.Equal(450, vm.Counts["packet:all"]);
            Assert.Equal(0, vm.Counts["packet:arp"]);
            Assert.Equal(1, vm.Counts["flow:tcp"]);
            Assert.Equal(1, vm.Counts["flow:udp"]);

            // 排序态先按全量匹配集定序再切页：第 1 页仍是 200 行
            vm.SortPackets("size", true);
            Assert.Equal(200, vm.PacketRows.Count);
            vm.SortPackets(string.Empty, false);

            // 第 3 页只投影本页 50 行（页内投影，不构建全量视图行）
            vm.Pager.MoveTo(3);
            Assert.Equal(50, vm.PacketRows.Count);
            Assert.Equal(401, vm.PacketRows[0].Packet.Sequence);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void SelectPacket_DoesNotOpenDetailPanel()
    {
        // 包详情已改为独立窗口：选中包只在表格里高亮，不再自动展开详情
        var temp = Path.Combine(Path.GetTempPath(), "netlens-wb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var capture = graph.Get<CaptureViewModel>();
            var packet = Packet(1, "tcp 10.0.0.1:1234 -> 10.0.0.2:80");
            capture.Packets.Add(packet);
            capture.Packets.Flush();
            using var vm = new CaptureWorkbenchViewModel(capture, new ImmediateDispatcher());

            vm.SelectPacket(packet);
            Assert.False(vm.InspectOpen);

            // 工具栏 / 右键菜单显式打开时仍然生效
            vm.SetInspect(true);
            Assert.True(vm.InspectOpen);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static PacketRowDto Packet(long sequence, string flow) => new(
        sequence,
        sequence,
        DateTimeOffset.UnixEpoch.AddSeconds(sequence),
        ProtocolId.Ethernet,
        ProtocolId.Tcp,
        flow,
        60,
        60,
        PacketDirection.Outbound,
        PacketVerdict.Pass,
        0);

    private sealed class ImmediateDispatcher : IUiDispatcher
    {
        public bool CheckAccess() => true;

        public void Post(Action action) => action();

        public Task InvokeAsync(Func<Task> action) => action();
    }
}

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

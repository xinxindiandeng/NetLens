namespace NetLens.UI.Tests;

using System.Buffers.Binary;
using System.Collections.Specialized;
using System.Text;
using NetLens.Application.Dto;
using NetLens.Application.UseCases;
using NetLens.Kernel.Models;
using NetLens.UI;
using Xunit;

/// <summary>抓包视图模型失败路径（CI 无 Npcap/无管理员权限时的可读反馈与状态复位）。</summary>
public sealed class CaptureViewModelTests
{
    [Fact]
    public async Task Capture_InvalidInterface_FailsReadably_WithoutEnteringCapturingState()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            vm.SelectedMode = "网卡";
            vm.SelectedInterface = new NetworkInterfaceDto("no-such-device", "不存在的网卡", null, false, false, []);
            await vm.StartAsync(ct);

            Assert.False(vm.IsCapturing);
            Assert.StartsWith("失败：", vm.StatusText, StringComparison.Ordinal);
            Assert.Empty(vm.Packets);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_InvalidMaxPackets_FailsBeforeStarting()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            vm.MaxPacketsText = "abc";
            await vm.StartAsync(ct);
            Assert.False(vm.IsCapturing);
            Assert.Contains("包数上限", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_StopWhenIdle_IsNoOp_AndAppModeNeedsApp()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            await vm.StopAsync(ct);
            Assert.False(vm.IsCapturing);

            vm.SelectedMode = "应用";
            Assert.True(vm.IsAppMode);
            vm.SelectedApp = null;
            await vm.StartAsync(ct);
            Assert.False(vm.IsCapturing);
            Assert.Contains("失败：", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_ClearPackets_ResetsDisplayWithoutTouchingSessionState()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            var packet = new PacketRowDto(
                1,
                1,
                DateTimeOffset.UnixEpoch,
                NetLens.Kernel.Models.ProtocolId.Ethernet,
                NetLens.Kernel.Models.ProtocolId.Http1,
                "tcp 10.0.2.15:12345 -> 10.0.2.2:80",
                100,
                100,
                NetLens.Kernel.Models.PacketDirection.Outbound,
                NetLens.Kernel.Models.PacketVerdict.Pass,
                0);
            vm.Packets.Add(packet);
            vm.SelectedPacket = packet;
            Assert.Contains("表内 1 行", vm.StatisticsText, StringComparison.Ordinal);

            vm.ClearPackets();

            Assert.Empty(vm.Packets);
            Assert.Null(vm.SelectedPacket);
            Assert.Contains("已清空", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("表内 0 行", vm.StatisticsText, StringComparison.Ordinal);
            Assert.False(vm.IsCapturing);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_DisplayFilter_AppliesClearsAndKeepsPreviousOnInvalid()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "filter.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(HttpGetFrame(), UdpFrame()));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var library = graph.Get<MainViewModel>();
            library.ImportPath = pcapPath;
            await library.ImportAsync(ct);
            var sessionId = library.CurrentSessionId!.Value;

            var vm = graph.Get<CaptureViewModel>();

            // 尚未抓包（无会话）：给出可操作提示且不抛异常
            vm.DisplayFilter = "tcp.port == 80";
            await vm.ApplyDisplayFilterAsync(ct);
            Assert.StartsWith("失败：", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("显示过滤器", vm.StatusText, StringComparison.Ordinal);
            Assert.Empty(vm.Packets);

            vm.SessionId = sessionId;
            vm.DisplayFilter = string.Empty;
            await vm.ApplyDisplayFilterAsync(ct);
            Assert.Equal(2, vm.Packets.Count);
            Assert.Contains("已清除显示过滤器", vm.StatusText, StringComparison.Ordinal);

            vm.DisplayFilter = "tcp.port == 80";
            await vm.ApplyDisplayFilterAsync(ct);
            var matched = Assert.Single(vm.Packets);
            Assert.Contains(":80", matched.Flow, StringComparison.Ordinal);
            Assert.Contains("显示过滤器", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("1 行", vm.StatusText, StringComparison.Ordinal);

            // 非法表达式：失败状态 + 保留上一次生效的包表
            vm.DisplayFilter = "((((";
            await vm.ApplyDisplayFilterAsync(ct);
            Assert.StartsWith("失败：", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("显示过滤器", vm.StatusText, StringComparison.Ordinal);
            Assert.Single(vm.Packets);

            // 空白表达式等价清除过滤
            vm.DisplayFilter = "   ";
            await vm.ApplyDisplayFilterAsync(ct);
            Assert.Equal(2, vm.Packets.Count);
            Assert.Contains("已清除显示过滤器", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_DisplayFilter_ReloadsAllMatchingPacketsBeyondFirstPage()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            // 260 帧 > LivePageSize 200：过滤 / 清除后必须逐页拉全，不能只留第一页
            var frames = Enumerable.Repeat(UdpFrame(), 260).ToArray();
            var pcapPath = Path.Combine(temp, "many.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(frames));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var library = graph.Get<MainViewModel>();
            library.ImportPath = pcapPath;
            await library.ImportAsync(ct);
            var vm = graph.Get<CaptureViewModel>();
            vm.SessionId = library.CurrentSessionId!.Value;

            vm.DisplayFilter = string.Empty;
            await vm.ApplyDisplayFilterAsync(ct);
            Assert.Equal(260, vm.Packets.Count);

            vm.DisplayFilter = "udp.port == 9999";
            await vm.ApplyDisplayFilterAsync(ct);
            Assert.Equal(260, vm.Packets.Count);

            vm.DisplayFilter = string.Empty;
            await vm.ApplyDisplayFilterAsync(ct);
            Assert.Equal(260, vm.Packets.Count);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_Packets_IsBatchCollection_AndFilterReloadCoalescesNotifications()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            var pcapPath = Path.Combine(temp, "batch.pcap");
            File.WriteAllBytes(pcapPath, BuildPcap(HttpGetFrame(), UdpFrame()));
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var library = graph.Get<MainViewModel>();
            library.ImportPath = pcapPath;
            await library.ImportAsync(ct);
            var vm = graph.Get<CaptureViewModel>();
            vm.SessionId = library.CurrentSessionId!.Value;

            // F299：包表是 30 Hz 批量集合；一次筛选重载的两条追加合并为一条多元素 Add 通知。
            Assert.IsType<BatchObservableCollection<PacketRowDto>>(vm.Packets);
            var actions = new List<NotifyCollectionChangedAction>();
            vm.Packets.CollectionChanged += (_, e) => actions.Add(e.Action);

            vm.DisplayFilter = string.Empty;
            await vm.ApplyDisplayFilterAsync(ct);

            Assert.Equal(2, vm.Packets.Count);
            var action = Assert.Single(actions);
            Assert.Equal(NotifyCollectionChangedAction.Add, action);
            Assert.False(vm.Packets.HasPendingNotifications);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_UpdateTargets_RequiresActiveAppCapture_AndUseCaseIsWired()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();

            // 空闲时热更新：给出可读失败提示且不进入抓包状态。
            await vm.UpdateTargetsToSelectedAppAsync();
            Assert.StartsWith("失败：", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("更新目标", vm.StatusText, StringComparison.Ordinal);
            Assert.False(vm.IsCapturing);

            // 组合根已注册更新用例：无活动会话返回结构化错误（不是未注册/空引用）。
            // Windows 宿主先解析选择器再校验会话 → session_not_active；
            // 非 Windows 宿主真实应用目录不可用，范围解析先返回 catalog_unavailable。
            var useCase = graph.Get<UpdateCaptureTargetsUseCase>();
            var result = await useCase.ExecuteAsync(new UpdateCaptureTargetsCommand(1, Selectors: ["chrome"]), ct);
            Assert.False(result.IsSuccess);
            Assert.Equal(
                OperatingSystem.IsWindows() ? "capture.app.session_not_active" : "capture.app.catalog_unavailable",
                result.Error!.Code);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_StartupSelection_FlowsIntoStartRequest_AndSingleChipClearsIt()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            // 选择器确认（身份目标 + 排除 + 含子进程）：待启动范围进入请求，不依赖 SelectedApp。
            const string appId = "win:path:c:////apps////worker.exe";
            vm.SelectedMode = "应用";
            vm.ApplyAppSelection(new AppCaptureSelection(
                AppIds: [appId],
                ExcludeSelectors: ["helper"],
                IncludeChildren: true));
            Assert.True(vm.HasAppSelection);
            Assert.NotNull(vm.AppSelection);
            Assert.Equal("已选 1 个目标 · 含子进程 · 排除 1 项", vm.AppSelectionText);

            var pending = vm.BuildStartRequest(proxy: null, maxPackets: 5);
            Assert.Null(pending.Interface);
            Assert.Equal(5, pending.MaxPackets);
            Assert.Equal([appId], pending.AppIds);
            Assert.Null(pending.Apps);
            Assert.Equal(["helper"], pending.ExcludeApps);
            Assert.Null(pending.ExcludeAppIds);
            Assert.True(pending.IncludeChildren);

            // 单选应用 chip 覆盖多选：清空待启动范围，请求回退为固定实例 PID 选择器。
            vm.SelectedApp = new RunningAppDto(4321, "worker.exe", @"C://Apps//worker.exe");
            Assert.False(vm.HasAppSelection);
            Assert.Empty(vm.AppSelectionText);
            var single = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Equal(["pid:4321"], single.Apps);
            Assert.Null(single.AppIds);
            Assert.Empty(single.ExcludeApps ?? []);
            Assert.False(single.IncludeChildren);

            // 再次应用选择器：清空单选应用；网卡模式下请求不带应用范围（待启动范围保留）。
            vm.ApplyAppSelection(new AppCaptureSelection(Selectors: ["pid:100"], ExcludeAppIds: ["win:name:helper"], IncludeChildren: false));
            Assert.Null(vm.SelectedApp);
            Assert.Equal("已选 1 个目标 · 排除 1 项", vm.AppSelectionText);
            vm.SelectedMode = "网卡";
            var nic = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Null(nic.Apps);
            Assert.Null(nic.AppIds);
            Assert.False(nic.IncludeChildren);
            Assert.NotNull(vm.AppSelection);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_AppMode_DoesNotInheritNicBpfFilter()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            // 网卡模式输入 BPF：请求携带该表达式。
            vm.SelectedMode = "网卡";
            vm.BpfFilter = " udp port 53 ";
            var nic = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Equal("udp port 53", nic.BpfFilter);

            // 切到应用模式：界面不暴露内核 BPF，残留表达式不得进入请求（否则目标应用流量在内核被全部滤掉）。
            vm.SelectedMode = "应用";
            vm.ApplyAppSelection(new AppCaptureSelection(Selectors: ["pid:4321"]));
            Assert.Equal(" udp port 53 ", vm.BpfFilter);
            var app = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Null(app.BpfFilter);
            Assert.Equal(["pid:4321"], app.Apps);

            // 切回网卡模式后原 BPF 仍生效（未被应用模式清空）。
            vm.SelectedMode = "网卡";
            var nicAgain = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Equal("udp port 53", nicAgain.BpfFilter);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task Capture_MultipleInterfaces_FlowIntoStartRequest_AndLastOneStaysSelected()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            var nicA = new NetworkInterfaceDto("dev-a", "网卡 A", null, false, true, ["10.0.0.1"]);
            var nicB = new NetworkInterfaceDto("dev-b", "网卡 B", null, false, true, ["10.0.0.2"]);
            vm.SelectedMode = "网卡";
            vm.SelectedInterface = nicA;
            vm.ToggleInterfaceSelection(nicB);
            Assert.Equal(2, vm.SelectedInterfaces.Count);

            // F199：多选（>1）走 Interfaces 多源归并，主选仍回填 Interface。
            var multi = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Equal(["dev-a", "dev-b"], multi.Interfaces);
            Assert.Equal("dev-a", multi.Interface);

            // 取消一张回落单张：不带 Interfaces，走原单接口链路。
            vm.ToggleInterfaceSelection(nicB);
            var single = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Null(single.Interfaces);
            Assert.Equal("dev-a", single.Interface);

            // 只剩一张时再点它不清空（避免退回自动选卡）。
            vm.ToggleInterfaceSelection(nicA);
            Assert.Single(vm.SelectedInterfaces);

            // 应用模式不带网卡选择（即使已多选）。
            vm.ToggleInterfaceSelection(nicB);
            vm.SelectedMode = "应用";
            vm.ApplyAppSelection(new AppCaptureSelection(Selectors: ["pid:1"]));
            var app = vm.BuildStartRequest(proxy: null, maxPackets: null);
            Assert.Null(app.Interfaces);
            Assert.Null(app.Interface);
        }
        finally
        {
            DeleteTempDirectory(temp);
        }
    }

    [Fact]
    public async Task RefreshInterfaces_KeepsSelection_AndRefreshApps_DoesNotResetInterfaces()
    {
        var ct = TestContext.Current.CancellationToken;
        var temp = CreateTempDirectory();
        try
        {
            using var graph = AppComposition.Build(Path.Combine(temp, "netlens.db"));
            var vm = graph.Get<CaptureViewModel>();
            await vm.LoadAsync(ct);

            var nicA = new NetworkInterfaceDto("dev-a", "网卡 A", null, false, true, ["10.0.0.1"]);
            var nicB = new NetworkInterfaceDto("dev-b", "网卡 B", null, false, true, ["10.0.0.2"]);
            vm.SelectedMode = "网卡";

            if (vm.Interfaces.Count >= 2)
            {
                // 有真实网卡的环境：多选真实网卡后刷新，选择按 Id 保留（不重置回主选网卡）。
                var first = vm.Interfaces[0];
                var second = vm.Interfaces[1];
                vm.SelectedInterface = first;
                vm.ToggleInterfaceSelection(second);
                await vm.RefreshInterfacesAsync(ct);
                Assert.Equal([first.Id, second.Id], vm.SelectedInterfaces.Select(item => item.Id));

                // 应用列表刷新只重载应用候选，不影响网卡选择。
                await vm.RefreshAppsAsync(ct);
                Assert.Equal([first.Id, second.Id], vm.SelectedInterfaces.Select(item => item.Id));
            }
            else
            {
                // 无真实网卡 / 仅一张的环境：伪造选择刷新后不静默清空（无可用网卡时保留原选择）。
                vm.SelectedInterface = nicA;
                vm.ToggleInterfaceSelection(nicB);
                await vm.RefreshInterfacesAsync(ct);
                if (vm.Interfaces.Count == 0)
                {
                    Assert.Equal(["dev-a", "dev-b"], vm.SelectedInterfaces.Select(item => item.Id));
                }
                else
                {
                    Assert.Single(vm.SelectedInterfaces);
                }
            }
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
        return WrapIpv4(tcp, 6);
    }

    private static byte[] UdpFrame()
    {
        var payload = Encoding.ASCII.GetBytes("hello");
        var udp = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt16BigEndian(udp, 5353);
        BinaryPrimitives.WriteUInt16BigEndian(udp.AsSpan(2), 9999);
        BinaryPrimitives.WriteUInt16BigEndian(udp.AsSpan(4), (ushort)udp.Length);
        payload.CopyTo(udp, 8);
        return WrapIpv4(udp, 17);
    }

    private static byte[] WrapIpv4(byte[] transport, byte protocol)
    {
        var ip = new byte[20 + transport.Length];
        ip[0] = 0x45;
        BinaryPrimitives.WriteUInt16BigEndian(ip.AsSpan(2), (ushort)ip.Length);
        ip[8] = 64;
        ip[9] = protocol;
        new byte[] { 10, 0, 0, 1 }.CopyTo(ip, 12);
        new byte[] { 10, 0, 0, 2 }.CopyTo(ip, 16);
        transport.CopyTo(ip, 20);

        var frame = new byte[14 + ip.Length];
        new byte[] { 0x02, 0, 0, 0, 0, 2 }.CopyTo(frame, 0);
        new byte[] { 0x02, 0, 0, 0, 0, 1 }.CopyTo(frame, 6);
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(12), 0x0800);
        ip.CopyTo(frame, 14);
        return frame;
    }
}

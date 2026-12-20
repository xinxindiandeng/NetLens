namespace NetLens.UI.Tests;

using NetLens.Application.Dto;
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

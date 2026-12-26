namespace NetLens.UI.Tests;

using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using NetLens.Services.LocalServices;
using NetLens.Services.Update;
using NetLens.UI;
using Xunit;

/// <summary>本地服务面板视图模型自检（API / MCP / 更新）：端口校验、启停、Token 一次性显示、日志、渠道与不可用版本源。</summary>
public sealed class LocalServicePanelsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ApiViewModel_ValidatesPortsStartsStopsAndShowsLogs()
    {
        using var service = new LocalApiService();
        var vm = new ApiViewModel(service);
        Assert.Equal(3, vm.Endpoints.Count);
        Assert.False(vm.IsRunning);
        Assert.False(vm.HasToken);

        // 非法端口与未确认的非回环启动都被拒绝。
        vm.PortText = "80";
        vm.Start();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains("1024", vm.StatusText, StringComparison.Ordinal);
        Assert.False(vm.IsRunning);

        var port = FreePort();
        vm.PortText = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        vm.LoopbackOnly = false;
        vm.Start();
        Assert.Contains("显式确认", vm.StatusText, StringComparison.Ordinal);
        Assert.False(vm.IsRunning);

        // 回环启动 → 访问端点 → 刷新日志。
        vm.LoopbackOnly = true;
        vm.Start();
        Assert.True(vm.IsRunning);
        Assert.Contains("运行中", vm.StatusText, StringComparison.Ordinal);
        Assert.Contains(port.ToString(System.Globalization.CultureInfo.InvariantCulture), vm.Example, StringComparison.Ordinal);

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        var response = await http.GetAsync($"http://127.0.0.1:{port}/api/v1/health", Ct).ConfigureAwait(true);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        vm.RefreshLogs();
        Assert.Contains(vm.Logs, static entry => entry.Path == "/api/v1/health" && entry.StatusCode == 200);

        // Token 仅生成后显示一次；清除后不再要求鉴权。
        vm.GenerateToken();
        Assert.True(vm.HasToken);
        Assert.True(vm.HasTokenText);
        Assert.NotEmpty(vm.TokenText);
        vm.ClearToken();
        Assert.False(vm.HasToken);
        Assert.False(vm.HasTokenText);

        vm.Language = "csharp";
        Assert.Contains("HttpClient", vm.Example, StringComparison.Ordinal);

        vm.Stop();
        Assert.False(vm.IsRunning);
        Assert.Contains("已停止", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void ApiViewModel_WithoutService_ReportsNotWired()
    {
        var vm = new ApiViewModel(null);
        Assert.False(vm.CanStart);
        vm.Start();
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        vm.GenerateToken();
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public void McpViewModel_ValidatesPortStartsStopsAndExportsConfig()
    {
        using var service = new McpServerService();
        var vm = new McpViewModel(service);
        Assert.Equal(3, vm.Tools.Count);
        Assert.Contains("tools/call", vm.HelpText, StringComparison.Ordinal);

        vm.PortText = "70000";
        vm.Start();
        Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
        Assert.False(vm.IsRunning);

        var port = FreePort();
        vm.PortText = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        vm.Start();
        Assert.True(vm.IsRunning);
        Assert.Equal($"http://127.0.0.1:{port}/mcp", vm.ConnectionText);
        Assert.Contains($"http://127.0.0.1:{port}/mcp", vm.ConfigJson, StringComparison.Ordinal);

        vm.Stop();
        Assert.False(vm.IsRunning);
        Assert.Equal("（服务未启动）", vm.ConnectionText);

        var none = new McpViewModel(null);
        none.Start();
        Assert.Contains("未装配", none.StatusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UpdateViewModel_LoadsStateSwitchesChannelAndReportsUnavailableFeed()
    {
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(root, "netlens.db"));
            var vm = new UpdateViewModel(graph.Get<UpdateService>(), graph.Get<HotSwapService>());

            await vm.LoadAsync(Ct).ConfigureAwait(true);
            Assert.NotEqual("—", vm.CurrentVersionText);
            Assert.Equal("Stable", vm.ChannelText);
            Assert.Contains("当前版本", vm.Summary, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(vm.HotSwapText));

            await vm.SetChannelAsync("Beta", Ct).ConfigureAwait(true);
            Assert.Equal("Beta", vm.ChannelText);
            Assert.Contains("Beta", vm.StatusText, StringComparison.Ordinal);

            await vm.SetChannelAsync("Nightly", Ct).ConfigureAwait(true);
            Assert.Equal("Nightly", vm.ChannelText);

            await vm.SetChannelAsync("nope", Ct).ConfigureAwait(true);
            Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
            Assert.Equal("Nightly", vm.ChannelText);

            // 版本源未接入：检查如实返回不可用，计划如实给出失败原因，不伪造成功。
            await vm.CheckAsync(Ct).ConfigureAwait(true);
            Assert.Contains("版本源不可用", vm.StatusText, StringComparison.Ordinal);
            Assert.Contains("unavailable", vm.Summary, StringComparison.Ordinal);

            await vm.PlanAsync(Ct).ConfigureAwait(true);
            Assert.Contains("失败", vm.PlanText, StringComparison.Ordinal);
            Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);

            await vm.RollbackAsync(Ct).ConfigureAwait(true);
            Assert.Contains("失败", vm.StatusText, StringComparison.Ordinal);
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

    [Fact]
    public async Task UpdateViewModel_WithoutServices_ReportsNotWired()
    {
        var vm = new UpdateViewModel(null, null);
        await vm.LoadAsync(Ct).ConfigureAwait(true);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.SetChannelAsync("Beta", Ct).ConfigureAwait(true);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.CheckAsync(Ct).ConfigureAwait(true);
        Assert.Contains("未装配", vm.StatusText, StringComparison.Ordinal);
        await vm.RefreshHotSwapAsync(Ct).ConfigureAwait(true);
        Assert.Contains("未装配", vm.HotSwapText, StringComparison.Ordinal);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }
}

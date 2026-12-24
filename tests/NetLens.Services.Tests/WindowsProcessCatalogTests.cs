namespace NetLens.Services.Tests;

using System.Security.Principal;
using NetLens.Modules.Capture;
using Xunit;

/// <summary>
/// Windows 进程目录实测（仅 Windows 执行断言，其他平台直接返回）：
/// 完整列表能取到当前测试进程的路径与提升态，发布者读取不抛异常；
/// 轻量列表与按需描述保持只读路径/时间，不填充窗口 / 提升 / 发布者扩展字段。
/// </summary>
public sealed class WindowsProcessCatalogTests
{
    [Fact]
    public void ListProcesses_OnWindows_ReportsCurrentProcessFields()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var catalog = new WindowsProcessCatalog();
        Assert.True(catalog.IsAvailable(out var reason));
        Assert.Null(reason);

        // 1) 完整列表：当前测试进程必在其中，且带路径；提升态与当前进程令牌一致。
        var processes = catalog.ListProcesses();
        var self = processes.FirstOrDefault(process => process.Pid == Environment.ProcessId);
        Assert.NotNull(self);
        Assert.False(string.IsNullOrWhiteSpace(self!.Name));
        Assert.NotNull(self.Path);
        Assert.Equal(ExpectedElevated(), self.IsElevated);

        // 2) 轻量列表（抓包热路径高频刷新）：不读取路径、窗口、提升态与发布者。
        var basic = catalog.ListProcessesBasic();
        Assert.Contains(basic, process => process.Pid == Environment.ProcessId);
        Assert.All(basic, process =>
        {
            Assert.Null(process.Path);
            Assert.False(process.HasWindow);
            Assert.False(process.IsElevated);
            Assert.Null(process.Publisher);
        });

        // 3) 按需描述单个进程：取到路径与启动时间，不附带扩展字段；非法 PID 返回 null。
        var described = catalog.TryDescribe(Environment.ProcessId);
        Assert.NotNull(described);
        Assert.Equal(Environment.ProcessId, described!.Pid);
        Assert.NotNull(described.Path);
        Assert.NotNull(described.StartTimeUtc);
        Assert.False(described.HasWindow);
        Assert.False(described.IsElevated);
        Assert.Null(described.Publisher);
        Assert.Null(catalog.TryDescribe(0));
    }

    private static bool ExpectedElevated()
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }
}

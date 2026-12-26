namespace NetLens.TShark.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Modules.TShark;
using Xunit;

/// <summary>tshark 定位器、子进程宿主与模块装配测试（真实进程路径仅在存在对应命令时验证）。</summary>
public sealed class TSharkHostAndLocatorTests
{
    [Fact]
    public void Locator_ExplicitExistingFile_IsReturnedFirst()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-tshark-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            var exe = Path.Combine(temp, OperatingSystem.IsWindows() ? "tshark.exe" : "tshark");
            File.WriteAllText(exe, "fake");
            var locator = new TSharkLocator([temp], explicitPath: exe);
            Assert.Equal(Path.GetFullPath(exe), locator.Find());
            Assert.Equal(Path.GetFullPath(exe), new TSharkLocator([], explicitPath: exe).Find());
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void Locator_ExtraDirectory_FindsExecutableName()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-tshark-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            var exe = Path.Combine(temp, OperatingSystem.IsWindows() ? "tshark.exe" : "tshark");
            File.WriteAllText(exe, "fake");
            // 显式不存在的路径不会命中，继续搜索额外目录。
            var locator = new TSharkLocator([Path.Combine(temp, "missing"), temp], explicitPath: Path.Combine(temp, "missing.exe"));
            Assert.Equal(Path.GetFullPath(exe), locator.Find());
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [Fact]
    public void ProcessHost_RunsRealProcess_AndCapturesOutput()
    {
        var host = new TSharkProcessHost(TimeSpan.FromSeconds(20));
        var result = host.Run("dotnet", ["--version"], TimeSpan.FromSeconds(20));

        Assert.True(result.Started, result.Error);
        Assert.True(result.Succeeded, $"exit={result.ExitCode}, stderr={result.StandardError}");
        Assert.False(result.TimedOut);
        Assert.Contains(Environment.Version.Major.ToString(System.Globalization.CultureInfo.InvariantCulture), result.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void ProcessHost_MissingExecutable_ReturnsStructuredFailure()
    {
        var host = new TSharkProcessHost(TimeSpan.FromSeconds(2));
        var missing = Path.Combine(Path.GetTempPath(), $"netlens-no-such-{Guid.NewGuid():N}.exe");

        var result = host.Run(missing, [], TimeSpan.FromSeconds(2));

        Assert.False(result.Started);
        Assert.False(result.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(result.Error));
    }

    [Fact]
    public void ProcessHost_Timeout_KillsProcessAndReportsTimedOut()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // 仅 Windows 有稳定的命令行 ping 作为长命令夹具。
        }

        var host = new TSharkProcessHost(TimeSpan.FromMilliseconds(150));
        // 直接调用系统 ping.exe（约 5 秒），不经 cmd.exe 中转：部分受限环境会拦截 cmd.exe 子进程。
        var ping = Path.Combine(Environment.SystemDirectory, "ping.exe");
        var result = host.Run(ping, ["-n", "6", "127.0.0.1"], TimeSpan.FromMilliseconds(150));

        Assert.True(result.Started, result.Error);
        Assert.True(result.TimedOut);
        Assert.False(result.Succeeded);
        Assert.Contains("未退出", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Module_WithLocatedTShark_CreatesFallback_AndStopDisposes()
    {
        var temp = Path.Combine(Path.GetTempPath(), $"netlens-tshark-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(temp);
        try
        {
            var exe = Path.Combine(temp, OperatingSystem.IsWindows() ? "tshark.exe" : "tshark");
            File.WriteAllText(exe, "fake");
            var module = new TSharkModule(locator: new TSharkLocator([], explicitPath: exe));
            Assert.Equal("tshark", module.Descriptor.Id);
            Assert.False(module.Descriptor.Required);
            Assert.Equal(NetLens.Kernel.Capabilities.ModuleLoadTrigger.OnFeatureUse, module.Descriptor.LoadTrigger);
            Assert.Equal(Path.GetFullPath(exe), module.TSharkPath);
            Assert.NotNull(module.Fallback);
            Assert.Equal("tshark", module.Fallback!.Metadata.FilterName);
            await module.StartAsync(CancellationToken.None);
            await module.StopAsync(CancellationToken.None);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}

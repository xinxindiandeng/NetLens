namespace NetLens.Cli.Tests;

using NetLens.Cli.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Modules.Rules;
using NetLens.Services.Proxy;
using NetLens.Services.Replay;
using NetLens.Services.Rules;
using Xunit;

/// <summary>组合根显式装配校验：P1 第三批的代理/规则/重放契约与服务可解析。</summary>
public sealed class ProxyRuleReplayCompositionTests
{
    [Fact]
    public void Build_ResolvesProxyRuleReplayServicesAndContracts()
    {
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var graph = CliComposition.Build(Path.Combine(root, "netlens.db"));
            Assert.NotNull(graph.Get<IProxyServer>());
            Assert.NotNull(graph.Get<ICertificateAuthority>());
            Assert.NotNull(graph.Get<ISystemProxy>());
            Assert.NotNull(graph.Get<IRuleStore>());
            Assert.NotNull(graph.Get<IBreakpointController>());
            Assert.NotNull(graph.Get<IPacketSender>());
            Assert.NotNull(graph.Get<ProxyService>());
            Assert.NotNull(graph.Get<RuleService>());
            Assert.NotNull(graph.Get<ReplayService>());
            Assert.NotNull(graph.Get<IReplayEngine>());
            Assert.NotNull(graph.Get<IRewriteEngine>());
            Assert.NotNull(graph.Get<SequenceAdjustmentTable>());
            Assert.NotNull(graph.Get<TcpSequenceCompensator>());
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
}

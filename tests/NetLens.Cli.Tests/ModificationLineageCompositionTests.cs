namespace NetLens.Cli.Tests;

using NetLens.Cli.Composition;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Services.Lineage;
using NetLens.Services.Modification;
using NetLens.Services.Recapture;
using Xunit;

public sealed class ModificationLineageCompositionTests
{
    [Fact]
    public async Task Build_ResolvesModificationLineageRecaptureContractsAndServices()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var graph = CliComposition.Build(Path.Combine(root, "netlens.db"));
            Assert.NotNull(graph.Get<IModificationEngine>());
            Assert.NotNull(graph.Get<ILineageMatcher>());
            Assert.NotNull(graph.Get<ILineageStore>());
            var controller = graph.Get<IRawInterceptController>();
            Assert.NotNull(controller);
            Assert.False(controller.IsSupported);
            var correlator = graph.Get<RecaptureCorrelationService>();
            var modification = graph.Get<ModificationService>();
            var lineage = graph.Get<LineageService>();
            Assert.NotNull(correlator);
            Assert.NotNull(modification);
            Assert.NotNull(lineage);
            Assert.Empty(modification.GetPendingIntercepts());
            Assert.Equal(0, correlator.Metrics.Active);
            Assert.Empty(await lineage.QueryAsync(new LineageQuery(), ct));

            var plan = await modification.PlanAsync(
                new ModificationPlanRequest(
                    null,
                    null,
                    null,
                    MutationPlane.RawPacket,
                    ModificationChannel.RawInterceptModify,
                    Ops: [new MutationOp(MutationKind.Insert, 0, Data: [0x01])]),
                ct);
            Assert.NotNull(plan.LineageId);
            Assert.NotNull(await lineage.GetAsync(plan.LineageId!.Value, ct));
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

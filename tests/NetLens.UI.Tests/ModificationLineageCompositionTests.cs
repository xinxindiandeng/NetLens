namespace NetLens.UI.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;
using NetLens.Services.Lineage;
using NetLens.Services.Modification;
using NetLens.Services.Recapture;
using NetLens.UI;
using Xunit;

public sealed class ModificationLineageCompositionTests
{
    [Fact]
    public async Task Build_ResolvesModificationLineageRecaptureServices()
    {
        var ct = TestContext.Current.CancellationToken;
        var root = Path.Combine(Path.GetTempPath(), "netlens-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            using var graph = AppComposition.Build(Path.Combine(root, "netlens.db"));
            Assert.NotNull(graph.Get<IModificationEngine>());
            Assert.NotNull(graph.Get<ILineageMatcher>());
            Assert.NotNull(graph.Get<ILineageStore>());
            Assert.False(graph.Get<IRawInterceptController>().IsSupported);
            var correlator = graph.Get<RecaptureCorrelationService>();
            var modification = graph.Get<ModificationService>();
            var lineage = graph.Get<LineageService>();
            Assert.NotNull(correlator);
            Assert.NotNull(modification);
            Assert.NotNull(lineage);
            Assert.Empty(modification.GetPendingIntercepts());
            Assert.Equal(0, correlator.Metrics.Active);
            Assert.Empty(await lineage.QueryAsync(new LineageQuery(), ct));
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

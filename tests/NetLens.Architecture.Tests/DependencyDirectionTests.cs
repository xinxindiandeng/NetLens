namespace NetLens.Architecture.Tests;

using System.Reflection;
using NetLens.Application.UseCases;
using NetLens.Cli.Composition;
using NetLens.Kernel.Models;
using NetLens.Modules.Capture;
using NetLens.Modules.Classification;
using NetLens.Modules.Dissection;
using NetLens.Modules.Filtering;
using NetLens.Modules.Flows;
using NetLens.Modules.Storage;
using NetLens.Modules.TShark;
using NetLens.Services.Session;
using NetLens.UI;
using Xunit;

/// <summary>L6 架构守护：依赖方向 UI → Application → Services → Modules → Kernel，Kernel 仅 BCL，模块间零互引。</summary>
public sealed class DependencyDirectionTests
{
    private static readonly Assembly Kernel = typeof(PacketBuffer).Assembly;
    private static readonly Assembly Capture = typeof(FileCaptureSourceFactory).Assembly;
    private static readonly Assembly Classification = typeof(ClassificationModule).Assembly;
    private static readonly Assembly Dissection = typeof(DissectorPipeline).Assembly;
    private static readonly Assembly Filtering = typeof(FilteringModule).Assembly;
    private static readonly Assembly Flows = typeof(FlowTable).Assembly;
    private static readonly Assembly Storage = typeof(InMemorySessionStore).Assembly;
    private static readonly Assembly TShark = typeof(TSharkModule).Assembly;
    private static readonly Assembly Services = typeof(SessionService).Assembly;
    private static readonly Assembly Application = typeof(ImportCaptureFileUseCase).Assembly;
    private static readonly Assembly Cli = typeof(CliComposition).Assembly;
    private static readonly Assembly Ui = typeof(App).Assembly;
    private static readonly string[] ModuleOnlyKernel = ["NetLens.Kernel"];

    [Fact]
    public void Kernel_ReferencesOnlyBcl()
    {
        var refs = ReferencedNames(Kernel);
        Assert.DoesNotContain(refs, name => name.StartsWith("NetLens.", StringComparison.Ordinal));
        Assert.DoesNotContain(refs, name => name.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, name => name.Contains("SharpPcap", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, name => name.Contains("Avalonia", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, name => name.Contains("PacketDotNet", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("Capture")]
    [InlineData("Classification")]
    [InlineData("Dissection")]
    [InlineData("Filtering")]
    [InlineData("Flows")]
    [InlineData("Storage")]
    [InlineData("TShark")]
    public void Modules_DependOnlyOnKernel(string moduleName)
    {
        var assembly = moduleName switch
        {
            "Capture" => Capture,
            "Classification" => Classification,
            "Dissection" => Dissection,
            "Filtering" => Filtering,
            "Flows" => Flows,
            "TShark" => TShark,
            _ => Storage,
        };
        var netLensRefs = ReferencedNames(assembly).Where(name => name.StartsWith("NetLens.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(ModuleOnlyKernel, netLensRefs);
    }

    [Fact]
    public void Services_DependsOnKernelAndModules_NotOnApplicationOrHost()
    {
        var refs = ReferencedNames(Services);
        Assert.DoesNotContain("NetLens.Application", refs);
        Assert.DoesNotContain("NetLens.Cli", refs);
        Assert.DoesNotContain("NetLens.UI", refs);
        Assert.Contains("NetLens.Kernel", refs);
    }

    [Fact]
    public void Application_DependsOnKernelAndServices_NotOnModulesOrHost()
    {
        var refs = ReferencedNames(Application);
        Assert.DoesNotContain(refs, name => name.StartsWith("NetLens.Modules.", StringComparison.Ordinal));
        Assert.DoesNotContain("NetLens.Cli", refs);
        Assert.DoesNotContain("NetLens.UI", refs);
        Assert.Contains("NetLens.Kernel", refs);
        Assert.Contains("NetLens.Services", refs);
    }

    [Fact]
    public void OnlyHost_ReferencesApplicationAndCli()
    {
        foreach (var assembly in new[] { Kernel, Capture, Classification, Dissection, Filtering, Flows, Storage, TShark, Services, Application, Ui })
        {
            Assert.DoesNotContain("NetLens.Cli", ReferencedNames(assembly));
        }

        Assert.Contains("NetLens.Application", ReferencedNames(Cli));
    }

    [Fact]
    public void Ui_DependsOnApplicationAndServices_NotOnCli()
    {
        var refs = ReferencedNames(Ui);
        Assert.Contains("NetLens.Application", refs);
        Assert.Contains("NetLens.Services", refs);
        Assert.Contains("NetLens.Kernel", refs);
        Assert.DoesNotContain("NetLens.Cli", refs);
        Assert.DoesNotContain(refs, name => name.Contains("Sqlite", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(refs, name => name.Contains("SharpPcap", StringComparison.OrdinalIgnoreCase));
    }

    private static string[] ReferencedNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty).ToArray();
}

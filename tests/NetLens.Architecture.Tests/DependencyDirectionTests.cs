namespace NetLens.Architecture.Tests;

using System.Reflection;
using NetLens.Application.UseCases;
using NetLens.Cli.Composition;
using NetLens.Kernel.Models;
using NetLens.Modules.Ai;
using NetLens.Modules.Automation;
using NetLens.Modules.Capture;
using NetLens.Modules.Classification;
using NetLens.Modules.Codecs;
using NetLens.Modules.DeviceBridge;
using NetLens.Modules.Dissection;
using NetLens.Modules.Filtering;
using NetLens.Modules.Flows;
using NetLens.Modules.Knowledge;
using NetLens.Modules.Plugins;
using NetLens.Modules.Proxy;
using NetLens.Modules.Realtime;
using NetLens.Modules.Remote;
using NetLens.Modules.Rules;
using NetLens.Modules.Scripts;
using NetLens.Modules.Storage;
using NetLens.Modules.Toolbox;
using NetLens.Modules.TShark;
using NetLens.Modules.Tunnel;
using NetLens.Modules.Update;
using NetLens.Modules.WeChat;
using NetLens.Services.Session;
using NetLens.UI;
using Xunit;

/// <summary>L6 架构守护：依赖方向 UI → Application → Services → Modules → Kernel，Kernel 仅 BCL，模块间零互引。</summary>
public sealed class DependencyDirectionTests
{
    private static readonly Assembly Kernel = typeof(PacketBuffer).Assembly;
    private static readonly Assembly Ai = typeof(AiModule).Assembly;
    private static readonly Assembly Automation = typeof(AutomationModule).Assembly;
    private static readonly Assembly Capture = typeof(FileCaptureSourceFactory).Assembly;
    private static readonly Assembly Classification = typeof(ClassificationModule).Assembly;
    private static readonly Assembly Codecs = typeof(CodecsModule).Assembly;
    private static readonly Assembly DeviceBridge = typeof(DeviceBridgeModule).Assembly;
    private static readonly Assembly Dissection = typeof(DissectorPipeline).Assembly;
    private static readonly Assembly Filtering = typeof(FilteringModule).Assembly;
    private static readonly Assembly Flows = typeof(FlowTable).Assembly;
    private static readonly Assembly Plugins = typeof(PluginsModule).Assembly;
    private static readonly Assembly Knowledge = typeof(KnowledgeModule).Assembly;
    private static readonly Assembly Storage = typeof(InMemorySessionStore).Assembly;
    private static readonly Assembly TShark = typeof(TSharkModule).Assembly;
    private static readonly Assembly Proxy = typeof(ProxyModule).Assembly;
    private static readonly Assembly Rules = typeof(RulesModule).Assembly;
    private static readonly Assembly Realtime = typeof(RealtimeModule).Assembly;
    private static readonly Assembly Remote = typeof(RemoteModule).Assembly;
    private static readonly Assembly Scripts = typeof(ScriptsModule).Assembly;
    private static readonly Assembly Toolbox = typeof(ToolboxModule).Assembly;
    private static readonly Assembly Tunnel = typeof(TunnelModule).Assembly;
    private static readonly Assembly Update = typeof(UpdateModule).Assembly;
    private static readonly Assembly WeChat = typeof(WxapkgFormatHandler).Assembly;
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
    [InlineData("Ai")]
    [InlineData("Automation")]
    [InlineData("Capture")]
    [InlineData("Classification")]
    [InlineData("Codecs")]
    [InlineData("Tunnel")]
    [InlineData("DeviceBridge")]
    [InlineData("Remote")]
    [InlineData("Scripts")]
    [InlineData("Toolbox")]
    [InlineData("Dissection")]
    [InlineData("Filtering")]
    [InlineData("Flows")]
    [InlineData("Plugins")]
    [InlineData("Knowledge")]
    [InlineData("Storage")]
    [InlineData("TShark")]
    [InlineData("Proxy")]
    [InlineData("Rules")]
    [InlineData("Realtime")]
    [InlineData("Update")]
    [InlineData("WeChat")]
    public void Modules_DependOnlyOnKernel(string moduleName)
    {
        var assembly = moduleName switch
        {
            "Ai" => Ai,
            "Automation" => Automation,
            "Capture" => Capture,
            "Classification" => Classification,
            "Codecs" => Codecs,
            "Tunnel" => Tunnel,
            "DeviceBridge" => DeviceBridge,
            "Remote" => Remote,
            "Scripts" => Scripts,
            "Toolbox" => Toolbox,
            "Dissection" => Dissection,
            "Filtering" => Filtering,
            "Flows" => Flows,
            "Plugins" => Plugins,
            "Knowledge" => Knowledge,
            "TShark" => TShark,
            "Proxy" => Proxy,
            "Rules" => Rules,
            "Realtime" => Realtime,
            "Update" => Update,
            "WeChat" => WeChat,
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
        foreach (var assembly in new[] { Kernel, Ai, Automation, Capture, Classification, Codecs, DeviceBridge, Dissection, Filtering, Flows, Plugins, Knowledge, Remote, Scripts, Storage, TShark, Toolbox, Tunnel, Proxy, Rules, Realtime, Update, WeChat, Services, Application, Ui })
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

    [Fact]
    public void UiViewModels_ExposeNoAvaloniaOrArcTypes()
    {
        // UI 规范 §30.6：视图模型只出现 DTO/值类型与 UI 服务契约，保住 headless 可测性。
        var violations = Ui
            .GetTypes()
            .Where(type => !type.IsNested && type.Name.EndsWith("ViewModel", StringComparison.Ordinal))
            .SelectMany(type => ExposedTypes(type).Select(member => (ViewModel: type.Name, Member: member)))
            .Where(item => IsUiFrameworkType(item.Member))
            .Select(item => $"{item.ViewModel}: {item.Member.FullName}")
            .ToArray();
        Assert.Empty(violations);
    }

    [Fact]
    public void UiServiceContracts_ExposeNoUiFrameworkTypes()
    {
        // UI 规范 §30.6：契约与聚合快照只出现接口 / DTO，实现类才允许用 Avalonia（UiServices.cs）。
        var violations = Ui
            .GetTypes()
            .Where(type => type.IsPublic && type.Namespace == "NetLens.UI.Services")
            .SelectMany(type => ExposedTypes(type).Select(member => (Contract: type.Name, Member: member)))
            .Where(item => IsUiFrameworkType(item.Member))
            .Select(item => $"{item.Contract}: {item.Member.FullName}")
            .ToArray();
        Assert.Empty(violations);
    }

    [Fact]
    public void UiServiceImplementations_DoNotReferenceModules()
    {
        // 界面层只能经 Application 用例访问业务：服务实现里出现模块名即越过依赖方向。
        var directory = Path.GetDirectoryName(SourceFile("src", "NetLens.UI", "Services", "UiServices.cs"))!;
        var offenders = Directory
            .GetFiles(directory, "*.cs")
            .Where(file => File.ReadAllText(file).Contains("NetLens.Modules", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToArray();
        Assert.Empty(offenders);
    }

    [Fact]
    public void ShellPages_AllRoutedToPageRoots()
    {
        // UI 规范 §30.6：新增 <see cref="ShellPage"/> 成员必须同时登记页面根控件，否则导航后空白。
        var source = File.ReadAllText(SourceFile("src", "NetLens.UI", "MainWindow.cs"));
        var missing = Enum
            .GetValues<ShellPage>()
            .Where(page => !source.Contains($"_pageRoots[ShellPage.{page}]", StringComparison.Ordinal))
            .Select(page => page.ToString())
            .ToArray();
        Assert.Empty(missing);
    }

    /// <summary>从测试输出目录向上找到仓库内源文件（源码扫描类断言用）。</summary>
    private static string SourceFile(params string[] relative)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine([directory.FullName, .. relative]);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("找不到源文件：" + Path.Combine(relative));
    }

    private static IEnumerable<Type> ExposedTypes(Type type)
    {
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static))
        {
            yield return property.PropertyType;
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
        {
            yield return field.FieldType;
        }

        foreach (var constructor in type.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            foreach (var parameter in constructor.GetParameters())
            {
                yield return parameter.ParameterType;
            }
        }
    }

    private static bool IsUiFrameworkType(Type type)
    {
        if (type.Namespace is { } ns
            && (ns.StartsWith("Avalonia", StringComparison.Ordinal) || ns.StartsWith("TKCode.Arc", StringComparison.Ordinal)))
        {
            return true;
        }

        if (type.IsArray)
        {
            return IsUiFrameworkType(type.GetElementType()!);
        }

        return type.IsGenericType && type.GetGenericArguments().Any(IsUiFrameworkType);
    }

    private static string[] ReferencedNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty).ToArray();
}

namespace NetLens.Plugins.Tests;

using NetLens.Kernel.Contracts;
using NetLens.Modules.Plugins;
using Xunit;

/// <summary>插件清单发现与兼容性判定（M15 骨架）。</summary>
public sealed class PluginDiscoveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "netlens-plugin-" + Guid.NewGuid().ToString("N"));

    public PluginDiscoveryTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public async Task Discover_SeparatesDeclarativeIncompatibleAndUnsupportedKind()
    {
        Write("acme.iot", """
            { "id": "acme.iot", "name": "ACME IoT", "version": "1.0.0", "minHostVersion": "2.3.0",
              "kind": "Declarative", "capabilities": ["knowledge-pack"] }
            """);
        Write("acme.future", """
            { "id": "acme.future", "name": "未来插件", "version": "1.0.0", "minHostVersion": "9.0.0",
              "kind": "Declarative", "capabilities": ["knowledge-pack"] }
            """);
        Write("acme.dotnet", """
            { "id": "acme.dotnet", "name": "进程内插件", "version": "1.0.0", "minHostVersion": "3.0.0",
              "kind": "DotNet", "entryAssembly": "Acme.dll", "capabilities": ["packet-format"] }
            """);
        Write("acme.broken", "{ \"id\": \"acme.broken\", \"kind\": \"DotNet\", \"entryAssembly\": \"..\\\\evil.dll\" }");

        var manager = new PluginManager(Path.Combine(_root, "plugins"));
        var result = await manager.DiscoverAsync(TestContext.Current.CancellationToken);

        Assert.Equal(4, result.Count);
        Assert.Equal(PluginState.Discovered, Find(result, "acme.iot").State);
        Assert.Equal(PluginState.Incompatible, Find(result, "acme.future").State);
        Assert.Contains("低于插件要求", Find(result, "acme.future").LastError, StringComparison.Ordinal);
        Assert.Equal(PluginState.Failed, Find(result, "acme.dotnet").State);
        Assert.Contains("入口程序集不存在", Find(result, "acme.dotnet").LastError, StringComparison.Ordinal);
        Assert.Equal(PluginState.Failed, Find(result, "acme.broken").State);
        Assert.Contains("PLG-2001", Find(result, "acme.broken").LastError, StringComparison.Ordinal);
        Assert.True(manager.List().Select(p => p.Id).SequenceEqual(result.Select(p => p.Id)));
    }

    [Fact]
    public void Parse_RejectsBadIdAndMissingCapabilitiesEntry()
    {
        var loader = new PluginManifestLoader();

        var badId = loader.Parse("""{ "id": "ACME.Bad", "name": "x", "version": "1.0.0", "minHostVersion": "3.0.0", "kind": "Declarative" }"""u8, out var idError);
        Assert.Null(badId);
        Assert.Contains("Id 非法", idError, StringComparison.Ordinal);

        var badCapability = loader.Parse("""{ "id": "acme.ok", "name": "x", "version": "1.0.0", "minHostVersion": "3.0.0", "kind": "Declarative", "capabilities": [" "] }"""u8, out var capError);
        Assert.Null(badCapability);
        Assert.Contains("能力列表无效", capError, StringComparison.Ordinal);

        var dotnetNoEntry = loader.Parse("""{ "id": "acme.ok", "name": "x", "version": "1.0.0", "minHostVersion": "3.0.0", "kind": "DotNet" }"""u8, out var entryError);
        Assert.Null(dotnetNoEntry);
        Assert.Contains("entryAssembly", entryError, StringComparison.Ordinal);
    }

    private static PluginInfo Find(IReadOnlyList<PluginInfo> plugins, string id) =>
        plugins.Single(p => p.Id == id);

    private void Write(string folder, string json)
    {
        var directory = Path.Combine(_root, "plugins", folder);
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "plugin.json"), json);
    }
}

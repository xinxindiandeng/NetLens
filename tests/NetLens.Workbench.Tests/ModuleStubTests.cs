namespace NetLens.Workbench.Tests;

using System.Text;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Codecs;
using NetLens.Modules.DeviceBridge;
using NetLens.Modules.Remote;
using NetLens.Modules.Scripts;
using NetLens.Modules.Toolbox;
using NetLens.Modules.Tunnel;
using Xunit;

/// <summary>
/// 第二批规划模块（M09 Codecs / M10 Tunnel / M11 DeviceBridge / M12 Remote / M17 Scripts / M22 Toolbox）的行为测试：
/// 编解码器登记与转换、字符集检测、字节差异、隧道帧编解码与网关 / 虚拟 DNS / MSS 钳制、配对邀请与兑换、
/// 远程源声明与结构化不可用、脚本编译 / 超时、工具箱目录与执行适配器。
/// </summary>
public sealed class ModuleStubTests
{
    [Fact]
    public async Task CodecRegistry_ListsBuiltIns_RunsDecoders_AndRegistersOwnedCodecs()
    {
        var registry = CodecRegistry.CreateDefault();
        Assert.Equal(BuiltInCodecs.All.Count, registry.All.Count);
        Assert.Equal("builtin", registry.OwnerOf("hex"));
        Assert.Contains(registry.All, codec => codec.Id == "base64");
        Assert.Contains(registry.All, codec => codec.Id == "gzip");

        var hex = registry.Find("hex")!;
        var toHex = await hex.TransformAsync(new CodecRequest(Encoding.ASCII.GetBytes("Hello")), TestContext.Current.CancellationToken);
        Assert.True(toHex.IsSuccess, toHex.Error);
        Assert.Equal("48656c6c6f", Encoding.ASCII.GetString(toHex.Output));

        var fromHex = await hex.TransformAsync(
            new CodecRequest(Encoding.ASCII.GetBytes("48 65 6c 6c 6f"), new Dictionary<string, string> { ["encode"] = "true" }),
            TestContext.Current.CancellationToken);
        Assert.True(fromHex.IsSuccess, fromHex.Error);
        Assert.Equal("Hello", Encoding.ASCII.GetString(fromHex.Output));

        var bad = await hex.TransformAsync(
            new CodecRequest(Encoding.ASCII.GetBytes("zz"), new Dictionary<string, string> { ["encode"] = "true" }),
            TestContext.Current.CancellationToken);
        Assert.False(bad.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(bad.Error));

        var base64 = registry.Find("base64")!;
        var base64Decoded = await base64.TransformAsync(new CodecRequest(Encoding.ASCII.GetBytes("SGVsbG8=")), TestContext.Current.CancellationToken);
        Assert.True(base64Decoded.IsSuccess, base64Decoded.Error);
        Assert.Equal("Hello", Encoding.ASCII.GetString(base64Decoded.Output));

        registry.Register(new StubCodec("plugin.demo.echo"), "plugin:demo");
        Assert.Equal("plugin:demo", registry.OwnerOf("plugin.demo.echo"));
        Assert.True(registry.Unregister("plugin.demo.echo"));
        Assert.Null(registry.Find("plugin.demo.echo"));
    }

    [Fact]
    public async Task CodecRegistry_GzipRoundTrips_AndCharsetAndDiffHelpersWork()
    {
        var registry = CodecRegistry.CreateDefault();
        var gzip = registry.Find("gzip")!;
        var plain = Encoding.UTF8.GetBytes("netlens-compress-payload-0123456789");
        var encode = await gzip.TransformAsync(new CodecRequest(plain, new Dictionary<string, string> { ["encode"] = "true" }), TestContext.Current.CancellationToken);
        Assert.True(encode.IsSuccess, encode.Error);
        Assert.NotEqual(plain, encode.Output);
        var decode = await gzip.TransformAsync(new CodecRequest(encode.Output), TestContext.Current.CancellationToken);
        Assert.True(decode.IsSuccess, decode.Error);
        Assert.Equal(plain, decode.Output);

        var bom = new byte[] { 0xEF, 0xBB, 0xBF, 0xE4, 0xBD, 0xA0, 0xE5, 0xA5, 0xBD };
        var detected = CharsetDetector.Detect(bom);
        Assert.True(detected.HasBom);
        var text = CharsetDetector.DecodeToString(bom, out var detectedAgain);
        Assert.Contains("你好", text, StringComparison.Ordinal);
        Assert.True(detectedAgain.HasBom);

        var same = CodecDiffService.Compare([1, 2, 3, 4], [1, 2, 3, 4]);
        Assert.Equal(1.0, same.Similarity, 3);
        Assert.Empty(same.Spans);
        var diff = CodecDiffService.Compare([1, 2, 3, 4], [1, 9, 3, 4, 5]);
        Assert.True(diff.Similarity < 1.0);
        Assert.NotEmpty(diff.Spans);
    }

    [Fact]
    public void TunnelFrameCodec_RoundTrips_AndRejectsMalformedFrames()
    {
        var codec = new TunnelFrameCodec(64);
        var message = new TunnelMessage(TunnelMessageType.IpPacketBatch, [1, 2, 3, 4], Flags: 3);
        var frame = codec.Encode(message);
        Assert.Equal(TunnelFrameCodec.HeaderLength + 4, frame.Length);
        Assert.True(TunnelFrameCodec.TryGetFrameLength(frame, out var total, out var lengthError));
        Assert.Null(lengthError);
        Assert.Equal(frame.Length, total);

        var decoded = codec.Decode(frame);
        Assert.Equal(TunnelMessageType.IpPacketBatch, decoded.Type);
        Assert.Equal((byte)3, decoded.Flags);
        Assert.Equal([1, 2, 3, 4], decoded.Payload);

        Assert.Throws<FormatException>(() => codec.Decode(frame.AsSpan(0, 3)));
        Assert.Throws<FormatException>(() => codec.Decode([.. frame, 0]));
        Assert.Throws<ArgumentException>(() => codec.Encode(new TunnelMessage(TunnelMessageType.Error, new byte[65])));
        Assert.False(TunnelFrameCodec.TryGetFrameLength([1, 2], out _, out var shortError));
        Assert.False(string.IsNullOrEmpty(shortError));
    }

    [Fact]
    public async Task TunnelGateway_RegistersSessions_PushesBackPackets_AndVirtualDnsMaps()
    {
        var gateway = new TunnelGatewayService(new TunnelGatewayOptions(Mtu: 1400));
        var id = Guid.NewGuid();
        var session = gateway.Register(id, "device-a", new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero));
        Assert.Equal(id, session.ConnectionId);
        Assert.Equal(1, gateway.SessionCount);
        Assert.Single(gateway.Sessions);

        var duplicate = gateway.Register(id, "device-a");
        Assert.Equal(session.AssignedAddress, duplicate.AssignedAddress);
        Assert.Equal(1, gateway.SessionCount);

        var packet = new byte[] { 0x45, 0x00, 0x00, 0x14 };
        Assert.True(gateway.PushBackPacket(id, packet));
        await using var enumerator = gateway.ReadBackPacketsAsync(id, TestContext.Current.CancellationToken).GetAsyncEnumerator(TestContext.Current.CancellationToken);
        Assert.True(await enumerator.MoveNextAsync());
        Assert.Equal(packet, enumerator.Current.ToArray());

        var ingested = new List<byte[]>();
        gateway.PacketIngested += (_, data) => ingested.Add(data.ToArray());
        Assert.True(await gateway.OnIpPacketAsync(id, packet, TestContext.Current.CancellationToken));
        Assert.Single(ingested);

        Assert.False(gateway.Unregister(Guid.NewGuid()));
        Assert.True(gateway.Unregister(id));
        Assert.Equal(0, gateway.SessionCount);
        await gateway.DisposeAsync();

        var dns = new VirtualDnsResolver();
        var first = dns.AddMapping("Example.COM");
        Assert.Equal(first, dns.AddMapping("example.com"));
        Assert.Equal(first, dns.Resolve("example.com"));
        Assert.True(dns.TryGetDomain(first, out var domain));
        Assert.Equal("example.com", domain);
        Assert.Null(dns.Resolve("missing.example.com"));
        dns.AddMapping("*.wild.test");
        Assert.NotNull(dns.Resolve("a.b.wild.test"));
        dns.Clear();
        Assert.Equal(0, dns.Count);

        var clamp = new MssClampService(1400);
        Assert.Equal(1400, clamp.TunnelMtu);
        Assert.Equal(1360, clamp.MaxMss);
        Assert.Null(clamp.RewriteSyn(new byte[] { 0x45 }));
    }

    [Fact]
    public async Task DevicePairing_CreatesOffer_RedeemsOnce_EnforcesExpiryAndRevoke()
    {
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 26, 10, 0, 0, TimeSpan.Zero));
        var service = new DevicePairingService(clock, new PairingOptions(TokenLifetime: TimeSpan.FromMinutes(5)));

        var offer = await service.CreateOfferAsync(new PairingOfferOptions(HostAddresses: ["192.168.1.9", "192.168.1.9"], ProxyPort: 17323), TestContext.Current.CancellationToken);
        Assert.NotEmpty(offer.Token);
        Assert.Equal(clock.UtcNow.AddMinutes(5), offer.ExpiresAt);
        Assert.Single(offer.Endpoints);
        Assert.Equal(17323, offer.Endpoints[0].Port);
        Assert.Contains("192.168.1.9", offer.QrPayload, StringComparison.Ordinal);
        Assert.NotNull(offer.FingerprintSha256);
        Assert.Equal(64, offer.FingerprintSha256.Length);
        Assert.Equal(1, service.PendingOfferCount);

        var redeemed = await service.RedeemAsync(offer.Token, new DeviceRegistration(" Pixel 9 ", DevicePlatform.Android, "Pixel 9"), TestContext.Current.CancellationToken);
        Assert.True(redeemed.IsSuccess, redeemed.Error?.Message);
        Assert.Equal("Pixel 9", redeemed.Value!.Name);
        Assert.Single(await service.ListPairedAsync(TestContext.Current.CancellationToken));

        var reused = await service.RedeemAsync(offer.Token, new DeviceRegistration("Second", DevicePlatform.Ios), TestContext.Current.CancellationToken);
        Assert.False(reused.IsSuccess);
        Assert.Equal("device.pairing_invalid", reused.Error!.Code);

        var emptyToken = await service.RedeemAsync("  ", new DeviceRegistration("X", DevicePlatform.Ios), TestContext.Current.CancellationToken);
        Assert.Equal("device.pairing_token_required", emptyToken.Error!.Code);
        var emptyName = await service.RedeemAsync("any", new DeviceRegistration(" ", DevicePlatform.Ios), TestContext.Current.CancellationToken);
        Assert.Equal("device.invalid_name", emptyName.Error!.Code);

        var second = await service.CreateOfferAsync(null, TestContext.Current.CancellationToken);
        clock.Advance(TimeSpan.FromMinutes(6));
        var expired = await service.RedeemAsync(second.Token, new DeviceRegistration("Late", DevicePlatform.Ios), TestContext.Current.CancellationToken);
        Assert.Equal("device.pairing_expired", expired.Error!.Code);

        Assert.True(await service.RevokeAsync(redeemed.Value.Id, TestContext.Current.CancellationToken));
        Assert.False(await service.RevokeAsync(redeemed.Value.Id, TestContext.Current.CancellationToken));
        Assert.Empty(await service.ListPairedAsync(TestContext.Current.CancellationToken));

        var endpoints = LanAddressSelector.Select(new PairingOfferOptions(HostAddresses: ["10.0.0.5"], ForVpnTunnel: true, TunnelPort: 17324), LanAddressSelector.DefaultPortalPort);
        Assert.Equal(17324, endpoints[0].Port);
        Assert.Equal("tunnel", endpoints[0].InterfaceName);
    }

    [Fact]
    public async Task RemoteSourceFactory_CreatesSources_AndOpenReportsStructuredUnsupported()
    {
        var factory = new RemoteSourceFactory();
        var agent = factory.CreateAgent(new RemoteAgentOptions("192.168.1.20", Token: "tok"));
        Assert.Equal(CaptureSourceKind.RemoteAgent, agent.Kind);
        Assert.Equal("remote.agent.unavailable", ((RemoteCaptureSourceBase)agent).UnavailableCode);

        var ex = await Assert.ThrowsAsync<NetLensException>(async () => await agent.OpenAsync(new CaptureOpenOptions(), TestContext.Current.CancellationToken));
        Assert.Equal(ErrorKind.Unsupported, ex.Error.Kind);
        Assert.Equal("remote.agent.unavailable", ex.Error.Code);

        var ssh = factory.CreateSsh(new SshTSharkOptions("10.0.0.8"));
        Assert.Equal(CaptureSourceKind.SshTShark, ssh.Kind);
        var rpcap = factory.CreateRpcap(new RpcapOptions("10.0.0.9"));
        Assert.Equal(CaptureSourceKind.Rpcap, rpcap.Kind);
        Assert.Throws<ArgumentNullException>(() => factory.CreateAgent(null!));
        Assert.ThrowsAny<ArgumentException>(() => factory.CreateSsh(new SshTSharkOptions("  ")));
    }

    [Fact]
    public async Task ScriptEngine_CompilesRoutesAndTimesOut()
    {
        var engine = ScriptEngine.CreateDefault(new ScriptEngineOptions(DefaultTimeoutMs: 80));
        Assert.Equal(3, engine.GetHostInfos().Count);
        Assert.Contains(engine.GetHostInfos(), info => info.Id == "csharp");
        Assert.Contains(engine.GetHostInfos(), info => info.Id == "python");
        Assert.Contains(engine.GetHostInfos(), info => info.Id == "javascript");

        var empty = await engine.CompileAsync(new ScriptSource("csharp", "  "), TestContext.Current.CancellationToken);
        Assert.False(empty.IsSuccess);
        Assert.Contains("为空", empty.Error!, StringComparison.Ordinal);

        var unknown = await engine.CompileAsync(new ScriptSource("ruby", "puts 1"), TestContext.Current.CancellationToken);
        Assert.False(unknown.IsSuccess);
        Assert.Contains("不支持的脚本语言", unknown.Error!, StringComparison.Ordinal);

        var skeleton = await engine.CompileAsync(new ScriptSource("csharp", "return 1;"), TestContext.Current.CancellationToken);
        Assert.False(skeleton.IsSuccess);
        Assert.False(string.IsNullOrWhiteSpace(skeleton.Error));

        var fake = new FakeScriptHost();
        var custom = new ScriptEngine(new Dictionary<string, IScriptHost> { ["fake"] = fake }, new ScriptEngineOptions(DefaultTimeoutMs: 60));
        var compiled = await custom.CompileAsync(new ScriptSource("fake", "ok"), TestContext.Current.CancellationToken);
        Assert.True(compiled.IsSuccess);
        var result = await custom.RunOnRequestAsync(compiled, new ScriptHookContext(SessionId: 7), TestContext.Current.CancellationToken);
        Assert.True(result.Success);
        Assert.Equal("request", fake.LastContext?.Phase);
        Assert.Equal(7, fake.LastContext?.SessionId);

        var timedOut = await custom.RunOnPacketAsync(compiled, null, TestContext.Current.CancellationToken);
        // 上一调用已消费请求；下一调用仍成功，仅证明阶段覆盖。
        Assert.True(timedOut.Success);
        Assert.Equal("packet", fake.LastContext?.Phase);

        fake.Delay = true;
        var timeout = await custom.RunAsync(compiled, new ScriptHookContext(), TestContext.Current.CancellationToken);
        Assert.False(timeout.Success);
        Assert.True(timeout.TimedOut);
        Assert.Contains("超时", timeout.Error!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ToolboxModule_ExposesCatalogAndInvoker()
    {
        var module = new ToolboxModule();
        Assert.Equal("toolbox", module.Descriptor.Id);
        var catalog = new ModuleToolboxCatalog();
        Assert.True(catalog.All.Count >= 30);
        Assert.NotNull(catalog.Find("hex"));
        Assert.Null(catalog.Find("no-such-tool"));
        Assert.Null(catalog.Find(" "));

        var invoker = new ModuleToolInvoker();
        var output = await invoker.InvokeAsync(new ToolboxInvokeRequest("base64", "SGVsbG8="), TestContext.Current.CancellationToken);
        Assert.False(string.IsNullOrWhiteSpace(output));
        await Assert.ThrowsAsync<FormatException>(async () => await invoker.InvokeAsync(new ToolboxInvokeRequest("no-such-tool", "x"), TestContext.Current.CancellationToken));
    }

    private sealed class FixedClock(DateTimeOffset now) : IClock
    {
        public DateTimeOffset UtcNow { get; private set; } = now;

        public long TimestampNanos => UtcNow.ToUnixTimeSeconds() * 1_000_000_000L;

        public void Advance(TimeSpan delta) => UtcNow += delta;
    }

    private sealed class StubCodec(string id) : ICodec
    {
        public string Id => id;

        public string Name => "桩编解码器";

        public CodecCapabilities Capabilities { get; } = new();

        public ValueTask<CodecResult> TransformAsync(CodecRequest request, CancellationToken ct = default) =>
            ValueTask.FromResult(CodecResult.Ok([.. request.Input]));
    }

    private sealed class FakeScriptHost : IScriptHost
    {
        public string Id => "fake";

        public ScriptHostCapabilities Capabilities { get; } = new();

        public bool Delay { get; set; }

        public ScriptHookContext? LastContext { get; private set; }

        public Task<CompiledScript> CompileAsync(ScriptSource source, CancellationToken ct = default) =>
            Task.FromResult(new CompiledScript(Guid.NewGuid().ToString("N"), source, Artifact: source.Source));

        public async ValueTask<ScriptHookResult> RunAsync(CompiledScript script, ScriptHookContext context, CancellationToken ct = default)
        {
            LastContext = context;
            if (Delay)
            {
                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);
            }

            return new ScriptHookResult(true, Output: context.Phase);
        }
    }
}

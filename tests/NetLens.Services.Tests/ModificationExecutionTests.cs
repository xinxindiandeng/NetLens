namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Sockets;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using Xunit;

public sealed class ModificationExecutionTests
{
    [Theory]
    [InlineData(ModificationChannel.BreakpointResume)]
    [InlineData(ModificationChannel.ProxyRewrite)]
    [InlineData(ModificationChannel.ReplayResend)]
    public async Task ExecuteAsync_UnsupportedChannels_ReturnStructuredUnsupported(ModificationChannel channel)
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new ModificationEngine();
        var plan = ModificationEngineTests.Plan([new MutationOp(MutationKind.PatchBytes, 0, Data: [0xAA])], channel: channel);
        var validation = engine.Validate(plan, ModificationEngineTests.Source());
        var ctx = ModificationEngineTests.Context(plan);

        var result = await engine.ExecuteAsync(plan, validation, ctx, ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ModificationStage.Failed, result.Stage);
        Assert.NotNull(result.Error);
        Assert.Equal(ErrorKind.Unsupported, result.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", result.Error.Code);
        Assert.Null(result.EmittedFrame);
    }

    [Fact]
    public async Task ExecuteAsync_InvalidValidation_ReturnsValidationFailure()
    {
        var ct = TestContext.Current.CancellationToken;
        var engine = new ModificationEngine();
        var plan = ModificationEngineTests.Plan([new MutationOp(MutationKind.Replace, 4, DeleteLength: 2, Data: [0xAA])]);
        var validation = engine.Validate(plan, ModificationEngineTests.Source());
        Assert.False(validation.IsValid);

        var result = await engine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorKind.Validation, result.Error!.Kind);
        Assert.Equal("mod.validation_failed", result.Error.Code);
    }

    [Fact]
    public async Task ExecuteAsync_RawInterceptModify_ChecksSupportPendingAndSubmitsDecision()
    {
        var ct = TestContext.Current.CancellationToken;
        var plan = ModificationEngineTests.Plan([new MutationOp(MutationKind.PatchBytes, 0, Data: [0xAA])]);
        var source = ModificationEngineTests.Source();
        var unsupported = new ModificationEngine(new InMemoryRawInterceptController(isSupported: false));
        var validation = unsupported.Validate(plan, source);

        var notSupported = await unsupported.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.False(notSupported.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, notSupported.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", notSupported.Error.Code);

        var controller = new InMemoryRawInterceptController(isSupported: true);
        var engine = new ModificationEngine(controller);
        var missing = await engine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.Equal("mod.intercept_missing", missing.Error!.Code);

        var gone = await engine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan, interceptId: Guid.NewGuid()), ct);
        Assert.Equal("mod.intercept_gone", gone.Error!.Code);

        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        var pending = controller.Enqueue(new PendingIntercept(Guid.Empty, 1, ModificationTestData.Flow(), PacketDirection.Outbound, 5, now));
        Assert.NotEqual(Guid.Empty, pending.Id);

        var result = await engine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan, interceptId: pending.Id), ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(ModificationStage.Released, result.Stage);
        Assert.Equal(pending.Id, result.InterceptId);
        byte[] expected = [0xAA, 0x20, 0x30, 0x40, 0x50];
        Assert.Equal(expected, result.EmittedFrame!.Value.ToArray());
        Assert.Empty(controller.Pending);
        var decision = Assert.Single(controller.Decisions);
        Assert.Equal(pending.Id, decision.InterceptId);
        Assert.Equal(RawInterceptVerdict.Modify, decision.Decision.Verdict);
        Assert.Equal(expected, decision.Decision.ModifiedFrame);
    }

    [Fact]
    public async Task ExecuteAsync_SenderInject_ValidatesDependenciesAndSendsUdp()
    {
        var ct = TestContext.Current.CancellationToken;
        var plan = ModificationEngineTests.Plan(
            [new MutationOp(MutationKind.PatchBytes, 0, Data: [0xAA])],
            channel: ModificationChannel.SenderInject);
        var validation = new ModificationEngine().Validate(plan, ModificationEngineTests.Source());
        Assert.True(validation.IsValid);

        var noSender = new ModificationEngine();
        var unsupported = await noSender.ExecuteAsync(
            plan,
            validation,
            ModificationEngineTests.Context(plan, target: new Endpoint(IPAddress.Loopback, 9)),
            ct);
        Assert.False(unsupported.IsSuccess);
        Assert.Equal(ErrorKind.Unsupported, unsupported.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", unsupported.Error.Code);

        var senderEngine = new ModificationEngine(sender: new PacketSender(new FakeClock(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero))));
        var noTarget = await senderEngine.ExecuteAsync(plan, validation, ModificationEngineTests.Context(plan), ct);
        Assert.Equal("mod.channel_unavailable", noTarget.Error!.Code);

        var invalidTarget = await senderEngine.ExecuteAsync(
            plan,
            validation,
            ModificationEngineTests.Context(plan, target: new Endpoint(IPAddress.Loopback, 0)),
            ct);
        Assert.False(invalidTarget.IsSuccess);
        Assert.Equal(ErrorKind.Network, invalidTarget.Error!.Kind);
        Assert.Equal("mod.send_failed", invalidTarget.Error.Code);

        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)receiver.Client.LocalEndPoint!).Port;
        var sent = await senderEngine.ExecuteAsync(
            plan,
            validation,
            ModificationEngineTests.Context(plan, target: new Endpoint(IPAddress.Loopback, port)),
            ct);
        Assert.True(sent.IsSuccess);
        Assert.Equal(ModificationStage.Sent, sent.Stage);
        Assert.NotNull(sent.Send);
        Assert.Equal(1, sent.Send!.SentCount);
        Assert.Equal(5, sent.Send.BytesSent);
        byte[] expected = [0xAA, 0x20, 0x30, 0x40, 0x50];
        Assert.Equal(expected, sent.EmittedFrame!.Value.ToArray());
    }
}

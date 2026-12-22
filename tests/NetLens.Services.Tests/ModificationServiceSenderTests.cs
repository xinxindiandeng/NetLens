namespace NetLens.Services.Tests;

using System.Net;
using System.Net.Sockets;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class ModificationServiceSenderTests
{
    private static readonly DateTimeOffset Start = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Execute_SenderInject_FailsWithoutEndpointThenSendsAndArmsSenderEcho()
    {
        var ct = TestContext.Current.CancellationToken;
        using var fixture = new ModificationServiceFixture(Start);
        byte[] payload = [0x10, 0x20, 0x30, 0x40, 0x50];
        var sessionId = await ModificationTestData.AddPacketAsync(fixture.Sessions, fixture.Clock, 1, payload, timestamp: Start);
        var request = new ModificationPlanRequest(
            sessionId,
            1,
            null,
            MutationPlane.RawPacket,
            ModificationChannel.SenderInject,
            Ops: [new MutationOp(MutationKind.PatchBytes, 0, Data: [0xAA])]);
        var plan = await fixture.Service.PlanAsync(request, ct);

        var failed = await fixture.Service.ExecuteAsync(plan, new ModificationExecutionOptions(ArmRecapture: false), ct);

        Assert.False(failed.IsSuccess);
        Assert.Equal(ModificationStage.Failed, failed.Stage);
        Assert.Equal(ErrorKind.Unsupported, failed.Error!.Kind);
        Assert.Equal("mod.channel_unavailable", failed.Error.Code);

        using var receiver = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var port = ((IPEndPoint)receiver.Client.LocalEndPoint!).Port;
        var options = new ModificationExecutionOptions(
            ArmRecapture: true,
            TargetEndpoint: new Endpoint(IPAddress.Loopback, port));
        var result = await fixture.Service.ExecuteAsync(plan, options, ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(ModificationStage.Sent, result.Stage);
        Assert.NotNull(result.Send);
        Assert.Equal(1, result.Send!.SentCount);
        Assert.Equal(5, result.Send.BytesSent);
        Assert.Null(result.InterceptId);
        byte[] expected = [0xAA, 0x20, 0x30, 0x40, 0x50];
        Assert.Equal(expected, result.EmittedFrame!.Value.ToArray());
        var lineage = await fixture.Store.GetAsync(plan.LineageId!.Value, ct);
        Assert.NotNull(lineage);
        Assert.Equal(ModificationStage.Sent, lineage!.State);
        Assert.Contains(lineage.Nodes, node => node.Kind == LineageNodeKind.Sent);
        Assert.True(fixture.Log.HasEvent(LogEvents.ModificationExecuted));
        var watch = Assert.Single(fixture.Correlator.ActiveWatches);
        Assert.Equal(RecaptureMatchPolicy.SenderEcho, watch.Policy);
        Assert.Equal(RecaptureTarget.ModifiedPacket, watch.Target);
        Assert.Equal(payload.Length, watch.ExpectedLength);
        Assert.Equal(plan.LineageId.Value, watch.LineageId);
    }
}

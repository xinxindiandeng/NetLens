namespace NetLens.Services.Tests;

using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Rules;
using Xunit;

public sealed class ModificationEngineTests
{
    private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void BuildPlan_ResolvesOpsAndDefaults()
    {
        var engine = new ModificationEngine(clock: new FakeClock(Now));
        var ops = new MutationOp[]
        {
            new(MutationKind.PatchBytes, 1, Data: [0xAA]),
            new(MutationKind.Insert, 0, Data: [0x01]),
        };
        var request = new ModificationPlanRequest(
            5,
            9,
            null,
            MutationPlane.RawPacket,
            ModificationChannel.RawInterceptModify,
            Ops: ops,
            RuleId: "rule-1",
            Notes: "demo");

        var plan = engine.BuildPlan(request, null, null);

        Assert.NotEqual(Guid.Empty, plan.Id);
        Assert.Null(plan.LineageId);
        Assert.Equal(5, plan.SessionId);
        Assert.Equal(9, plan.SourcePacketId);
        Assert.Equal(ModificationChannel.RawInterceptModify, plan.Channel);
        Assert.Equal(2, plan.ResolvedOps.Count);
        Assert.Equal([9L], plan.TargetPacketIds);
        Assert.Equal("rule-1", plan.RuleId);
        Assert.Equal("demo", plan.Notes);
        Assert.Equal(Now, plan.CreatedAt);
        Assert.True(plan.Repair.RecalcChecksums);
    }

    [Fact]
    public void Validate_AppliesAllMutationKinds_AndProducesPreview()
    {
        var engine = new ModificationEngine();
        var plan = Plan(
            [
                new MutationOp(MutationKind.PatchBytes, 1, Data: [0xAA, 0xBB]),
                new MutationOp(MutationKind.Insert, 0, Data: [0x01]),
                new MutationOp(MutationKind.Delete, 4, DeleteLength: 1, Length: 1),
                new MutationOp(MutationKind.Replace, 0, DeleteLength: 2, Data: [0xFF]),
                new MutationOp(MutationKind.Fill, 1, Length: 2, Fill: FillMode.Increment, Seed: 5, Step: 1),
            ]);

        var validation = engine.Validate(plan, Source());

        Assert.True(validation.IsValid);
        Assert.Null(validation.FailureCode);
        Assert.NotNull(validation.Preview);
        var preview = validation.Preview!;
        byte[] expected = [0xFF, 0x05, 0x06, 0x50];
        Assert.Equal(5, preview.OriginalLength);
        Assert.Equal(4, preview.ModifiedLength);
        Assert.Equal(-1, preview.LengthDelta);
        Assert.Equal(expected, preview.FramedBytes!.Value.ToArray());
        Assert.Equal(expected, preview.ModifiedPayload!.Value.ToArray());
        Assert.Equal(PayloadFingerprint.Compute(expected, 256), preview.Fingerprint);
        Assert.Equal(5, preview.FieldChanges.Count);
        Assert.Contains("5 -> 4", preview.DiffSummary, StringComparison.Ordinal);
        Assert.Empty(preview.Issues);
    }

    [Fact]
    public void Validate_ReportsValidationIssueCodes()
    {
        var engine = new ModificationEngine();
        var source = Source();

        var empty = engine.Validate(Plan([]), source);
        Assert.False(empty.IsValid);
        Assert.Contains(empty.Issues, issue => issue.Code == "MOD.EMPTY_RESULT");

        var missing = engine.Validate(Plan([new MutationOp(MutationKind.Insert, 0, Data: [0x01])]), null);
        Assert.False(missing.IsValid);
        Assert.Contains(missing.Issues, issue => issue.Code == "MOD.SOURCE_MISSING");

        var zeroDelete = engine.Validate(Plan([new MutationOp(MutationKind.Delete, 0, DeleteLength: 0)]), source);
        Assert.False(zeroDelete.IsValid);
        Assert.Contains(zeroDelete.Issues, issue => issue.Code == "MOD.DELETE_LENGTH_INVALID");

        var replaceRange = engine.Validate(Plan([new MutationOp(MutationKind.Replace, 4, DeleteLength: 2, Data: [0x01])]), source);
        Assert.False(replaceRange.IsValid);
        Assert.Contains(replaceRange.Issues, issue => issue.Code == "MOD.RANGE_OUT_OF_RANGE");

        var patchEmpty = engine.Validate(Plan([new MutationOp(MutationKind.PatchBytes, 0)]), source);
        Assert.False(patchEmpty.IsValid);
        Assert.Contains(patchEmpty.Issues, issue => issue.Code == "MOD.EMPTY_DATA");

        var fillZero = engine.Validate(Plan([new MutationOp(MutationKind.Fill, 0, Length: 0)]), source);
        Assert.False(fillZero.IsValid);
        Assert.Contains(fillZero.Issues, issue => issue.Code == "MOD.RANGE_OUT_OF_RANGE");

        var offset = engine.Validate(Plan([new MutationOp(MutationKind.Insert, 99, Data: [0x01])]), source);
        Assert.False(offset.IsValid);
        Assert.Contains(offset.Issues, issue => issue.Code == "MOD.OFFSET_OUT_OF_RANGE");

        var emptied = engine.Validate(Plan([new MutationOp(MutationKind.Delete, 0, DeleteLength: 5, Length: 5)]), source);
        Assert.False(emptied.IsValid);
        Assert.Equal("MOD.EMPTY_RESULT", emptied.FailureCode);

        var tooLarge = engine.Validate(
            Plan([new MutationOp(MutationKind.Insert, 0, Data: [0x01, 0x02, 0x03])], repair: new RepairOptions(MaxLengthDelta: 1)),
            source);
        Assert.False(tooLarge.IsValid);
        Assert.Contains(tooLarge.Issues, issue => issue.Code == "MOD.LENGTH_DELTA_EXCEEDED");

        var many = new List<MutationOp>();
        for (var i = 0; i < 257; i++)
        {
            many.Add(new MutationOp(MutationKind.PatchBytes, 0, Data: [0x01]));
        }

        var tooMany = engine.Validate(Plan(many), source);
        Assert.False(tooMany.IsValid);
        Assert.Contains(tooMany.Issues, issue => issue.Code == "MOD.TOO_MANY_OPS");
    }

    internal static ModificationPlan Plan(
        IReadOnlyList<MutationOp> ops,
        ModificationChannel channel = ModificationChannel.RawInterceptModify,
        RepairOptions? repair = null,
        long sourcePacketId = 1) =>
        new(
            Guid.NewGuid(),
            null,
            SessionId: 5,
            SourcePacketId: sourcePacketId,
            SourceExchangeId: null,
            MutationPlane.RawPacket,
            channel,
            ops,
            repair ?? new RepairOptions(),
            [sourcePacketId],
            null,
            null,
            Now,
            null);

    internal static RawPacketView Source() =>
        new(new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50 }, ModificationTestData.Flow(), PacketDirection.Outbound, 1, Now);

    internal static ModificationApplyContext Context(
        ModificationPlan plan,
        Guid? interceptId = null,
        Endpoint? target = null,
        Guid? pauseId = null) =>
        new(
            Guid.NewGuid(),
            plan.SessionId ?? 0,
            interceptId,
            pauseId,
            Source(),
            null,
            null,
            null,
            target);
}

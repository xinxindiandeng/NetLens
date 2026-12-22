namespace NetLens.Modules.Rules;

using System.Globalization;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

internal static class ModificationOpApplier
{
    internal static ModificationPreview Preview(ModificationPlan plan, RawPacketView? source)
    {
        var original = source?.Frame.ToArray() ?? [];
        var buffer = new List<byte>(original);
        var issues = new List<ModificationIssue>();
        var changes = new List<FieldChange>();
        for (var i = 0; i < plan.ResolvedOps.Count; i++)
        {
            ApplyOp(buffer, plan.ResolvedOps[i], i, issues, changes);
        }

        if (buffer.Count == 0)
        {
            issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.EMPTY_RESULT", "Modified payload is empty."));
        }

        var delta = buffer.Count - original.Length;
        if (Math.Abs(delta) > plan.Repair.MaxLengthDelta)
        {
            issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.LENGTH_DELTA_EXCEEDED", "Length delta exceeds MaxLengthDelta."));
        }

        var modified = buffer.ToArray();
        var fingerprint = PayloadFingerprint.Compute(modified, 256);
        var summary = string.Create(
            CultureInfo.InvariantCulture,
            $"length {original.Length} -> {modified.Length} (delta {delta}), ops {plan.ResolvedOps.Count}");
        return new ModificationPreview(
            original.Length,
            modified.Length,
            delta,
            changes,
            modified,
            modified,
            fingerprint,
            issues,
            [],
            summary);
    }

    private static void ApplyOp(
        List<byte> buffer,
        MutationOp op,
        int index,
        List<ModificationIssue> issues,
        List<FieldChange> changes)
    {
        var before = ModificationOpFill.SnapshotHex(buffer, Math.Clamp(op.Offset, 0, buffer.Count), 16);
        var data = ModificationOpFill.DataOf(op);
        switch (op.Kind)
        {
            case MutationKind.Insert:
                if (op.Offset < 0 || op.Offset > buffer.Count)
                {
                    issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.OFFSET_OUT_OF_RANGE", "Insert offset out of range.", op.Offset));
                    return;
                }

                buffer.InsertRange(op.Offset, data);
                break;

            case MutationKind.Delete:
            {
                var deleteLength = op.DeleteLength ?? op.Length;
                if (deleteLength <= 0 || op.Offset < 0 || op.Offset + deleteLength > buffer.Count)
                {
                    issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Delete range out of bounds.", op.Offset, deleteLength));
                    return;
                }

                buffer.RemoveRange(op.Offset, deleteLength);
                break;
            }

            case MutationKind.Replace:
            {
                var replacedLength = op.DeleteLength ?? op.Length;
                if (replacedLength < 0 || op.Offset < 0 || op.Offset + replacedLength > buffer.Count)
                {
                    issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Replace range out of bounds.", op.Offset, replacedLength));
                    return;
                }

                buffer.RemoveRange(op.Offset, replacedLength);
                buffer.InsertRange(op.Offset, data);
                break;
            }

            case MutationKind.PatchBytes:
                if (data.Length == 0 || op.Offset < 0 || op.Offset + data.Length > buffer.Count)
                {
                    issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Patch range out of bounds.", op.Offset, data.Length));
                    return;
                }

                for (var i = 0; i < data.Length; i++)
                {
                    buffer[op.Offset + i] = data[i];
                }

                break;

            case MutationKind.Fill:
            {
                var fillLength = op.Length > 0 ? op.Length : data.Length;
                if (fillLength <= 0 || op.Offset < 0 || op.Offset + fillLength > buffer.Count)
                {
                    issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Fill range out of bounds.", op.Offset, fillLength));
                    return;
                }

                var fill = ModificationOpFill.BuildFill(op, fillLength);
                for (var i = 0; i < fillLength; i++)
                {
                    buffer[op.Offset + i] = fill[i % fill.Length];
                }

                break;
            }

            case MutationKind.Expression:
                if (data.Length == 0 || op.Offset < 0 || op.Offset > buffer.Count)
                {
                    issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.EMPTY_DATA", "Expression has no bytes.", op.Offset));
                    return;
                }

                buffer.InsertRange(op.Offset, data);
                break;

            default:
                return;
        }

        var start = Math.Clamp(op.Offset, 0, buffer.Count);
        changes.Add(new FieldChange(
            "op[" + index.ToString("D2", CultureInfo.InvariantCulture) + "]",
            op.Kind.ToString(),
            before,
            ModificationOpFill.SnapshotHex(buffer, start, 16),
            op.Offset,
            op.DeleteLength ?? op.Length,
            IsGenerated: true));
    }
}

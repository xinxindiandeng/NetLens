namespace NetLens.Modules.Rules;

using NetLens.Kernel.Models;

internal static class ModificationOpValidator
{
    internal static List<ModificationIssue> Validate(ModificationPlan plan, RawPacketView? source)
    {
        var issues = new List<ModificationIssue>();
        if (plan.Plane == MutationPlane.Application)
        {
            if (plan.AppEdit is null)
            {
                if (plan.Channel != ModificationChannel.ReplayResend)
                {
                    issues.Add(new ModificationIssue(
                        ModificationIssueSeverity.Error,
                        "MOD.APP_EDIT_MISSING",
                        "应用平面计划缺少语义编辑。",
                        Hint: "提供 BreakpointEdit（Method/Url/Headers/Body 至少一项）。"));
                }
            }
            else if (!ModificationAppEdit.HasContent(plan.AppEdit))
            {
                issues.Add(new ModificationIssue(
                    ModificationIssueSeverity.Error,
                    "MOD.EMPTY_RESULT",
                    "应用平面语义编辑为空。",
                    Hint: "至少修改 Method/Url/Headers/Body 之一。"));
            }

            return issues;
        }

        if (plan.ResolvedOps.Count == 0)
        {
            issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.EMPTY_RESULT", "No mutation ops.", Hint: "Add field targets or byte ops."));
        }
        else if (plan.ResolvedOps.Count > 256)
        {
            issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.TOO_MANY_OPS", "Too many mutation ops."));
        }

        if (source is null)
        {
            issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.SOURCE_MISSING", "Missing source frame."));
            return issues;
        }

        var length = source.Frame.Length;
        foreach (var op in plan.ResolvedOps)
        {
            ValidateOp(op, length, issues);
        }

        return issues;
    }

    private static void ValidateOp(MutationOp op, int length, List<ModificationIssue> issues)
    {
        if (op.Offset < 0 || op.Offset > length)
        {
            issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.OFFSET_OUT_OF_RANGE", "Offset out of range.", op.Offset));
            return;
        }

        if (op.Kind == MutationKind.Delete)
        {
            var deleteLength = op.DeleteLength ?? op.Length;
            if (deleteLength <= 0)
            {
                issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.DELETE_LENGTH_INVALID", "Invalid delete length.", op.Offset, deleteLength));
            }
            else if (op.Offset + deleteLength > length)
            {
                issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Delete range out of bounds.", op.Offset, deleteLength));
            }

            return;
        }

        if (op.Kind == MutationKind.Replace)
        {
            var replacedLength = op.DeleteLength ?? op.Length;
            if (replacedLength < 0 || op.Offset + replacedLength > length)
            {
                issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Replace range out of bounds.", op.Offset, replacedLength));
            }

            if ((op.Data?.Length ?? 0) == 0 && string.IsNullOrEmpty(op.Expression) && replacedLength <= 0)
            {
                issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.EMPTY_DATA", "Replace has no data.", op.Offset));
            }

            return;
        }

        if (op.Kind == MutationKind.PatchBytes)
        {
            var patchLength = (op.Data?.Length ?? 0) > 0 ? op.Data!.Length : (op.Expression?.Length ?? 0);
            if (patchLength <= 0)
            {
                issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.EMPTY_DATA", "Patch has no data.", op.Offset));
            }
            else if (op.Offset + patchLength > length)
            {
                issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Patch range out of bounds.", op.Offset, patchLength));
            }

            return;
        }

        if (op.Kind == MutationKind.Fill && (op.Length <= 0 || op.Offset + op.Length > length))
        {
            issues.Add(new ModificationIssue(ModificationIssueSeverity.Error, "MOD.RANGE_OUT_OF_RANGE", "Fill range invalid.", op.Offset, op.Length));
        }
    }
}

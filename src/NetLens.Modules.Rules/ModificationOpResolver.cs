namespace NetLens.Modules.Rules;

using System.Text;
using NetLens.Kernel.Models;

internal static class ModificationOpResolver
{
    private const int MaxOps = 256;

    internal static IReadOnlyList<MutationOp> ResolveOps(ModificationPlanRequest request, DissectedPacket? dissected)
    {
        var ops = new List<MutationOp>();
        if (request.Ops is not null)
        {
            foreach (var op in request.Ops)
            {
                if (ops.Count >= MaxOps)
                {
                    break;
                }

                ops.Add(op);
            }

            return ops;
        }

        if (request.FieldTargets is null || dissected is null)
        {
            return ops;
        }

        foreach (var target in request.FieldTargets)
        {
            if (ops.Count >= MaxOps)
            {
                break;
            }

            var op = ResolveTarget(target, dissected);
            if (op is not null)
            {
                ops.Add(op);
            }
        }

        return ops;
    }

    private static MutationOp? ResolveTarget(FieldTarget target, DissectedPacket dissected)
    {
        if (string.IsNullOrWhiteSpace(target.FilterName))
        {
            return null;
        }

        FieldNode? match = null;
        var seen = 0;
        foreach (var node in dissected.Walk())
        {
            foreach (var field in node.Fields)
            {
                if (!string.Equals(field.FilterName, target.FilterName, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (seen == Math.Max(0, target.Occurrence))
                {
                    match = field;
                    break;
                }

                seen++;
            }

            if (match is not null)
            {
                break;
            }
        }

        if (match is null)
        {
            return null;
        }

        var data = target.Data ?? (string.IsNullOrEmpty(target.Expression) ? [] : Encoding.UTF8.GetBytes(target.Expression));
        var kind = target.Mode.Trim().ToLowerInvariant() switch
        {
            "insert" => MutationKind.Insert,
            "delete" => MutationKind.Delete,
            "fill" => MutationKind.Fill,
            "expression" => MutationKind.Expression,
            "patch" or "patchbytes" => MutationKind.PatchBytes,
            _ => MutationKind.Replace,
        };
        var offset = match.Offset + (target.RelativeOffset ?? 0);
        int? deleteLength = target.DeleteLength ?? (kind == MutationKind.Replace ? target.Length ?? data.Length : null);
        return new MutationOp(
            kind,
            offset,
            deleteLength,
            data.Length > 0 ? data : null,
            target.Length ?? data.Length,
            target.Fill,
            target.Expression,
            target.VariableName);
    }
}

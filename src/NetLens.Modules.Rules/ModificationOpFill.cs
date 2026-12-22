namespace NetLens.Modules.Rules;

using System.Runtime.InteropServices;
using System.Text;
using NetLens.Kernel.Models;

internal static class ModificationOpFill
{
    internal static byte[] DataOf(MutationOp op)
    {
        if (op.Data is { Length: > 0 } data)
        {
            return data;
        }

        return string.IsNullOrEmpty(op.Expression) ? [] : Encoding.UTF8.GetBytes(op.Expression);
    }

    internal static byte[] BuildFill(MutationOp op, int length)
    {
        var data = DataOf(op);
        if (op.Fill is not (FillMode.Random or FillMode.Increment or FillMode.Step) && data.Length > 0)
        {
            return data;
        }

        var result = new byte[length];
        if (op.Fill == FillMode.Random)
        {
            var state = (ulong)op.Seed;
            for (var i = 0; i < length; i++)
            {
                state += 0x9e3779b97f4a7c15UL;
                var z = state;
                z = (z ^ (z >> 30)) * 0xbf58476d1ce4e5b9UL;
                z = (z ^ (z >> 27)) * 0x94d049bb133111ebUL;
                result[i] = (byte)((z ^ (z >> 31)) & 0xFF);
            }

            return result;
        }

        if (op.Fill is FillMode.Increment or FillMode.Step)
        {
            var step = op.Fill == FillMode.Step && op.Step != 0 ? op.Step : 1;
            for (var i = 0; i < length; i++)
            {
                result[i] = (byte)((op.Seed + (i * step)) & 0xFF);
            }

            return result;
        }

        return data.Length > 0 ? data : [0];
    }

    internal static string SnapshotHex(List<byte> buffer, int offset, int maxBytes)
    {
        if (offset < 0 || offset >= buffer.Count || maxBytes <= 0)
        {
            return string.Empty;
        }

        var count = Math.Min(maxBytes, buffer.Count - offset);
        var span = CollectionsMarshal.AsSpan(buffer).Slice(offset, count);
        var text = Convert.ToHexStringLower(span);
        return count < maxBytes ? text : text + "...";
    }
}

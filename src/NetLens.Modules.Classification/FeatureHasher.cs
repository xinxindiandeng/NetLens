namespace NetLens.Modules.Classification;

using NetLens.Kernel.Contracts;
using NetLens.Kernel.Models;

/// <summary>分类缓存特征哈希（FNV-1a 64 位）：流键 + 应用协议 + 负载头，跨进程确定性。</summary>
public static class FeatureHasher
{
    private const ulong OffsetBasis = 14695981039346656037UL;
    private const ulong Prime = 1099511628211UL;

    /// <summary>计算分类输入的特征哈希。</summary>
    public static ulong Hash(ClassificationInput input, int payloadHeadBytes = 64)
    {
        var hash = OffsetBasis;
        hash = Mix(hash, (byte)input.Packet.TopProtocol);
        hash = Mix(hash, (byte)input.Packet.AppProtocol);
        if (input.Packet.FlowKey is { } key)
        {
            hash = Mix(hash, (byte)key.Transport);
            hash = MixAddress(hash, key.Src);
            hash = Mix(hash, (byte)(key.SrcPort & 0xFF));
            hash = Mix(hash, (byte)((key.SrcPort >> 8) & 0xFF));
            hash = MixAddress(hash, key.Dst);
            hash = Mix(hash, (byte)(key.DstPort & 0xFF));
            hash = Mix(hash, (byte)((key.DstPort >> 8) & 0xFF));
        }

        var sample = input.PayloadSample.Span;
        var limit = Math.Min(sample.Length, Math.Max(0, payloadHeadBytes));
        for (var i = 0; i < limit; i++)
        {
            hash = Mix(hash, sample[i]);
        }

        return hash;
    }

    private static ulong MixAddress(ulong hash, System.Net.IPAddress address)
    {
        var bytes = address.GetAddressBytes();
        for (var i = 0; i < bytes.Length; i++)
        {
            hash = Mix(hash, bytes[i]);
        }

        return hash;
    }

    private static ulong Mix(ulong hash, byte value) => unchecked((hash ^ value) * Prime);
}

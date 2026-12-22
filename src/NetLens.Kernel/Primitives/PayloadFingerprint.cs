namespace NetLens.Kernel.Primitives;

using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

/// <summary>载荷内容指纹（回抓匹配用，不保存原文）：SimHash64 + SHA-256 前缀 + 长度与采样信息。</summary>
/// <param name="SimHash64">采样窗口 SimHash 指纹。</param>
/// <param name="Sha256Prefix64">采样字节 SHA-256 前缀（64 位）。</param>
/// <param name="Length">原始载荷总长度。</param>
/// <param name="SampleBytes">实际采样字节数。</param>
public readonly record struct PayloadFingerprint(
    ulong SimHash64,
    ulong Sha256Prefix64,
    int Length,
    int SampleBytes)
{
    /// <summary>计算载荷指纹：首尾 + 等距采样，避免尾部长度字段干扰。</summary>
    /// <param name="payload">载荷字节。</param>
    /// <param name="sampleBytes">最大采样字节数（默认 256）。</param>
    public static PayloadFingerprint Compute(ReadOnlySpan<byte> payload, int sampleBytes = 256)
    {
        if (sampleBytes < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleBytes), sampleBytes, "采样字节数不能为负。");
        }

        if (payload.IsEmpty)
        {
            return new PayloadFingerprint(0, ShaPrefix64(ReadOnlySpan<byte>.Empty), 0, 0);
        }

        var target = Math.Max(sampleBytes, 1);
        var sampled = Sample(payload, target);
        var simHash = ComputeSimHash(sampled);
        var sha = ShaPrefix64(sampled);
        return new PayloadFingerprint(simHash, sha, payload.Length, sampled.Length);
    }

    /// <summary>计算与另一指纹的相似度（0~1）：SimHash 汉明距离、SHA 前缀命中与长度相似度加权。</summary>
    /// <param name="other">另一指纹。</param>
    public double Similarity(PayloadFingerprint other)
    {
        if (Length == 0 && other.Length == 0)
        {
            return 1d;
        }

        var equalBits = 64 - BitOperations.PopCount(SimHash64 ^ other.SimHash64);
        var hashSimilarity = equalBits / 64d;
        var shaSimilarity = Sha256Prefix64 == other.Sha256Prefix64 ? 1d : 0d;
        var maxLength = Math.Max(Length, other.Length);
        var lengthSimilarity = maxLength == 0 ? 1d : 1d - Math.Min(1d, Math.Abs(Length - other.Length) / (double)maxLength);
        return Math.Clamp((hashSimilarity * 0.55) + (shaSimilarity * 0.35) + (lengthSimilarity * 0.10), 0d, 1d);
    }

    /// <summary>判断长度是否在容差内（完全相等恒兼容）。</summary>
    /// <param name="length">候选长度。</param>
    /// <param name="tolerance">相对容差（默认 0.05）。</param>
    public bool LengthCompatible(int length, double tolerance = 0.05)
    {
        if (tolerance < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(tolerance), tolerance, "容差不能为负。");
        }

        if (length == Length)
        {
            return true;
        }

        var allowed = (int)Math.Floor(Math.Abs(Length) * tolerance);
        if (tolerance > 0 && allowed == 0 && Length > 0)
        {
            allowed = 1;
        }

        return Math.Abs(length - Length) <= allowed;
    }

    private static byte[] Sample(ReadOnlySpan<byte> payload, int target)
    {
        if (payload.Length <= target)
        {
            return payload.ToArray();
        }

        var result = new byte[target];
        if (target == 1)
        {
            result[0] = payload[0];
            return result;
        }

        for (var i = 0; i < target; i++)
        {
            var index = (int)((long)i * (payload.Length - 1) / (target - 1));
            result[i] = payload[index];
        }

        return result;
    }

    private static ulong ShaPrefix64(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(data, hash);
        return BinaryPrimitives.ReadUInt64BigEndian(hash);
    }

    private static ulong ComputeSimHash(ReadOnlySpan<byte> sample)
    {
        const uint fnvOffset = 2166136261;
        const uint fnvPrime = 16777619;
        Span<int> weights = stackalloc int[64];
        var updated = false;
        for (var i = 0; i < sample.Length; i++)
        {
            uint feature = fnvOffset;
            var windowEnd = Math.Min(sample.Length, i + 4);
            for (var j = i; j < windowEnd; j++)
            {
                feature ^= sample[j];
                feature *= fnvPrime;
            }

            ulong bitMask = ((ulong)feature << 32) | (uint)i;
            bitMask = Mix64(bitMask);
            for (var bit = 0; bit < 64; bit++)
            {
                weights[bit] += ((bitMask >> bit) & 1UL) == 1UL ? 1 : -1;
            }

            updated = true;
        }

        if (!updated)
        {
            return 0;
        }

        ulong simHash = 0;
        for (var bit = 0; bit < 64; bit++)
        {
            if (weights[bit] > 0)
            {
                simHash |= 1UL << bit;
            }
        }

        return simHash;
    }

    private static ulong Mix64(ulong value)
    {
        value ^= value >> 30;
        value *= 0xbf58476d1ce4e5b9UL;
        value ^= value >> 27;
        value *= 0x94d049bb133111ebUL;
        return value ^ (value >> 31);
    }
}

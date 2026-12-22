namespace NetLens.Kernel.Tests;

using System.Text;
using NetLens.Kernel.Primitives;
using Xunit;

public sealed class PayloadFingerprintTests
{
    [Fact]
    public void Compute_SimilarityAndLengthCompatibility()
    {
        var empty = PayloadFingerprint.Compute(ReadOnlySpan<byte>.Empty);
        Assert.Equal(0, empty.Length);
        Assert.Equal(0, empty.SampleBytes);
        Assert.Equal(1d, empty.Similarity(PayloadFingerprint.Compute(ReadOnlySpan<byte>.Empty)));

        var payload = Encoding.UTF8.GetBytes(new string('a', 1000));
        var fp = PayloadFingerprint.Compute(payload, 64);
        Assert.Equal(1000, fp.Length);
        Assert.Equal(64, fp.SampleBytes);
        Assert.Equal(1d, fp.Similarity(PayloadFingerprint.Compute(payload, 64)));

        var other = Encoding.UTF8.GetBytes(new string('b', 1000));
        Assert.True(fp.Similarity(PayloadFingerprint.Compute(other, 64)) < 1d);

        var shortFp = PayloadFingerprint.Compute(new byte[100], 32);
        Assert.True(shortFp.LengthCompatible(100));
        Assert.True(shortFp.LengthCompatible(105));
        Assert.False(shortFp.LengthCompatible(106));
        Assert.True(shortFp.LengthCompatible(101, 0.01));
        Assert.False(shortFp.LengthCompatible(102, 0.01));
        Assert.False(shortFp.LengthCompatible(101, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => PayloadFingerprint.Compute(payload, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => fp.LengthCompatible(100, -0.1));
    }
}

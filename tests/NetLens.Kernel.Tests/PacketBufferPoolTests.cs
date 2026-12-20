namespace NetLens.Kernel.Tests;

using NetLens.Kernel.Models;
using Xunit;

public sealed class PacketBufferPoolTests
{
    private static RawPacket Meta(int originalLength) => new(
        ReadOnlyMemory<byte>.Empty,
        LinkType: 1,
        InterfaceId: 0,
        Timestamp: DateTimeOffset.UnixEpoch,
        OriginalLength: originalLength,
        Direction: PacketDirection.Inbound,
        SourceKind: CaptureSourceKind.File);

    [Fact]
    public void Rent_ThenRelease_ReturnsOutstandingToZero()
    {
        var pool = new PacketBufferPool();
        var buffer = pool.Rent(new byte[] { 1, 2, 3 }, Meta(3));
        Assert.Equal(1, buffer.RefCount);
        Assert.Equal(1, pool.Outstanding);
        buffer.Release();
        Assert.Equal(0, pool.Outstanding);
        Assert.Equal(1, pool.ReturnedCount);
    }

    [Fact]
    public void Retain_DelaysReturnUntilAllReferencesReleased()
    {
        var pool = new PacketBufferPool();
        var buffer = pool.Rent(new byte[] { 1 }, Meta(1));
        buffer.Retain();
        Assert.Equal(2, buffer.RefCount);
        buffer.Release();
        Assert.Equal(1, pool.Outstanding);
        buffer.Release();
        Assert.Equal(0, pool.Outstanding);
    }

    [Fact]
    public void Retain_AfterReleased_ThrowsObjectDisposed()
    {
        var buffer = new PacketBufferPool().Rent(new byte[] { 1 }, Meta(1));
        buffer.Release();
        Assert.Throws<ObjectDisposedException>(() => buffer.Retain());
    }

    [Fact]
    public void Rent_KeepsTruncatedLengthsSeparate()
    {
        var buffer = new PacketBufferPool().Rent(new byte[] { 1, 2 }, Meta(10));
        Assert.True(buffer.IsTruncated);
        Assert.Equal(2, buffer.CapturedLength);
        Assert.Equal(10, buffer.OriginalLength);
        buffer.Release();
    }
}

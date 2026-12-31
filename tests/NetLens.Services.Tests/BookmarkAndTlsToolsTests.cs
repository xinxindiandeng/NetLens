namespace NetLens.Services.Tests;

using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using NetLens.Application.Common;
using NetLens.Application.UseCases;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Primitives;
using NetLens.Services.Bookmarks;
using NetLens.Services.Tls;
using Xunit;

/// <summary>书签服务（F59）与 TLS 证书链解析（acme.tls-tools 插件本体）测试。</summary>
public sealed class BookmarkAndTlsToolsTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    [Fact]
    public async Task BookmarkService_ValidatesId_MapsFailures_AndLogsToggle()
    {
        var log = new CollectingLogSink();
        var store = new FakeBookmarkStore();
        var service = new PacketBookmarkService(store, log, new FakeClock(DateTimeOffset.UnixEpoch));

        var invalid = await service.ToggleAsync(0, Ct);
        Assert.False(invalid.IsSuccess);
        Assert.Equal("app.packet.invalid_id", invalid.Error!.Code);

        var added = await service.ToggleAsync(7, Ct);
        Assert.True(added.IsSuccess);
        Assert.True(added.Value);
        Assert.True(log.HasEvent(LogEvents.PacketBookmarkToggled));
        var bookmarked = await service.IsBookmarkedAsync(7, Ct);
        Assert.True(bookmarked.Value);

        var removed = await service.ToggleAsync(7, Ct);
        Assert.True(removed.IsSuccess);
        Assert.False(removed.Value);
        Assert.False((await service.IsBookmarkedAsync(7, Ct)).Value);

        var missing = await new PacketBookmarkService(new FakeBookmarkStore { ThrowOnToggle = new KeyNotFoundException() }).ToggleAsync(7, Ct);
        Assert.False(missing.IsSuccess);
        Assert.Equal(ErrorKind.NotFound, missing.Error!.Kind);

        var failureLog = new CollectingLogSink();
        var failed = await new PacketBookmarkService(new FakeBookmarkStore { ThrowOnToggle = new IOException("disk") }, failureLog).ToggleAsync(7, Ct);
        Assert.False(failed.IsSuccess);
        Assert.Equal("storage.bookmark.write_failed", failed.Error!.Code);
        Assert.True(failureLog.HasEvent(LogEvents.StorageAuxWriteFailed));
    }

    [Fact]
    public async Task BookmarkUseCase_TogglesThroughStore()
    {
        var store = new FakeBookmarkStore();
        var useCase = new ManagePacketBookmarksUseCase(store, new UseCaseRunner());

        var first = await useCase.ToggleAsync(11, Ct);
        Assert.True(first.IsSuccess);
        Assert.True(first.Value);
        var query = await useCase.IsBookmarkedAsync(11, Ct);
        Assert.True(query.IsSuccess);
        Assert.True(query.Value);
        var second = await useCase.ToggleAsync(11, Ct);
        Assert.True(second.IsSuccess);
        Assert.False(second.Value);
    }

    [Fact]
    public void TlsChain_ParsesTls12CertificateList_InOrder_WithPemAndFlags()
    {
        var leaf = CreateCertificate("leaf.example.com", isCa: false);
        var ca = CreateCertificate("Test Root CA", isCa: true);
        var record = BuildTls12Record(MakeHandshakeChain(leaf, ca));

        var chain = TlsCertificateChain.Parse(Concat(HeaderBytes(), record));

        Assert.Equal(2, chain.Count);
        Assert.Contains("leaf.example.com", chain[0].Subject, StringComparison.Ordinal);
        Assert.False(chain[0].IsCa);
        Assert.Contains("Test Root CA", chain[1].Subject, StringComparison.Ordinal);
        Assert.True(chain[1].IsCa);
        Assert.Equal(64, chain[0].Sha256Fingerprint.Length);
        Assert.StartsWith("-----BEGIN CERTIFICATE-----", chain[0].Pem, StringComparison.Ordinal);
        Assert.Contains("-----END CERTIFICATE-----", chain[0].Pem, StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE KEY", chain[0].Pem, StringComparison.Ordinal);

        var pem = TlsCertificateChain.ToPem(chain);
        Assert.Equal(2, CountOccurrences(pem, "-----BEGIN CERTIFICATE-----"));
        Assert.EndsWith("\n", pem, StringComparison.Ordinal);
    }

    [Fact]
    public void TlsChain_ParsesTls13Layout_AndFragmentedHandshakeRecords()
    {
        var cert = CreateCertificate("tls13.example.com", isCa: false);
        var tls13 = BuildTls13Record(MakeHandshakeChain(cert));
        var parsed = TlsCertificateChain.Parse(tls13);
        Assert.Single(parsed);
        Assert.Contains("tls13.example.com", parsed[0].Subject, StringComparison.Ordinal);

        var handshake = MakeHandshakeChain(cert);
        var split = handshake.Length / 2;
        var fragmented = Concat(WrapRecord(handshake[..split]), WrapRecord(handshake[split..]));
        var fragmentedChain = TlsCertificateChain.Parse(Concat(HeaderBytes(), fragmented));
        Assert.Single(fragmentedChain);
        Assert.Equal(parsed[0].Sha256Fingerprint, fragmentedChain[0].Sha256Fingerprint);
    }

    [Fact]
    public void TlsChain_ReturnsEmpty_ForNonTlsBytes_AndEncryptedRecords()
    {
        Assert.Empty(TlsCertificateChain.Parse([0x45, 0x00, 0x00, 0x3c, 0x01, 0x02, 0x03, 0x04]));
        Assert.Empty(TlsCertificateChain.Parse([]));

        // 加密应用数据记录（content_type=23）中即使包裹证书字节也不能从明文还原
        var encryptedHeader = new byte[] { 0x16, 0x03, 0x03, 0x00, 0x10, 0x17, 0x03, 0x03 };
        Assert.Empty(TlsCertificateChain.Parse(encryptedHeader));
    }

    private static byte[] CreateCertificate(string commonName, bool isCa)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={commonName}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(isCa, isCa, 0, true));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        return certificate.RawData;
    }

    private static byte[] MakeHandshakeChain(params byte[][] certificates)
    {
        var list = new MemoryStream();
        foreach (var der in certificates)
        {
            WriteUInt24(list, der.Length);
            list.Write(der, 0, der.Length);
        }

        var listBytes = list.ToArray();
        var body = new MemoryStream();
        WriteUInt24(body, listBytes.Length);
        body.Write(listBytes, 0, listBytes.Length);
        var bodyBytes = body.ToArray();

        var handshake = new MemoryStream();
        handshake.WriteByte(11);
        WriteUInt24(handshake, bodyBytes.Length);
        handshake.Write(bodyBytes, 0, bodyBytes.Length);
        return handshake.ToArray();
    }

    private static byte[] BuildTls12Record(byte[] handshake) => WrapRecord(handshake);

    private static byte[] BuildTls13Record(byte[] handshake)
    {
        // 传入的是 TLS 1.2 布局的握手；这里仅用于单证书场景：重新按 TLS 1.3 布局编码
        var body = handshake.AsSpan(4).ToArray();
        var listLength = (body[0] << 16) | (body[1] << 8) | body[2];
        var list = body.AsSpan(3, listLength).ToArray();
        var certLength = (list[0] << 16) | (list[1] << 8) | list[2];
        var der = list.AsSpan(3, certLength).ToArray();

        var tls13List = new MemoryStream();
        WriteUInt24(tls13List, der.Length);
        tls13List.Write(der, 0, der.Length);
        tls13List.WriteByte(0);
        tls13List.WriteByte(0);
        var tls13ListBytes = tls13List.ToArray();

        var tls13Body = new MemoryStream();
        tls13Body.WriteByte(0);
        WriteUInt24(tls13Body, tls13ListBytes.Length);
        tls13Body.Write(tls13ListBytes, 0, tls13ListBytes.Length);
        var tls13BodyBytes = tls13Body.ToArray();

        var message = new MemoryStream();
        message.WriteByte(11);
        WriteUInt24(message, tls13BodyBytes.Length);
        message.Write(tls13BodyBytes, 0, tls13BodyBytes.Length);
        return WrapRecord(message.ToArray());
    }

    private static byte[] WrapRecord(byte[] payload)
    {
        var record = new byte[5 + payload.Length];
        record[0] = 0x16;
        record[1] = 0x03;
        record[2] = 0x03;
        record[3] = (byte)(payload.Length >> 8);
        record[4] = (byte)payload.Length;
        payload.CopyTo(record, 5);
        return record;
    }

    private static byte[] HeaderBytes() => [0x45, 0x00, 0x00, 0x3c, 0x00, 0x50, 0x10, 0x20];

    private static byte[] Concat(params byte[][] parts)
    {
        var all = new MemoryStream();
        foreach (var part in parts)
        {
            all.Write(part, 0, part.Length);
        }

        return all.ToArray();
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static void WriteUInt24(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 16));
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)value);
    }

    private sealed class FakeBookmarkStore : IBookmarkStore
    {
        private readonly HashSet<long> _ids = [];

        public Exception? ThrowOnToggle { get; set; }

        public ValueTask<bool> ToggleAsync(long packetId, CancellationToken ct)
        {
            if (ThrowOnToggle is { } error)
            {
                throw error;
            }

            return ValueTask.FromResult(!_ids.Remove(packetId) && _ids.Add(packetId));
        }

        public ValueTask<bool> IsBookmarkedAsync(long packetId, CancellationToken ct) => ValueTask.FromResult(_ids.Contains(packetId));
    }
}

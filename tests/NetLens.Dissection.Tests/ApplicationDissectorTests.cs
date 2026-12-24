namespace NetLens.Dissection.Tests;

using NetLens.Kernel.Models;
using NetLens.Modules.Dissection;
using Xunit;

/// <summary>应用层解析器测试：TLS（ClientHello/SNI/ALPN/截断）、HTTP/2（前言/帧/HPACK 静态表）、QUIC（长/短头部）。</summary>
public sealed class ApplicationDissectorTests
{
    [Fact]
    public void HttpUpgradeAndEventStream_AreLabelledAsWebSocketAndSse()
    {
        var webSocket = Run(FrameFixture.HttpWebSocketHandshakeFrame());
        var ws = webSocket.Root.Find("websocket");
        Assert.NotNull(ws);
        Assert.Contains("GET /chat", ws!.Summary, StringComparison.Ordinal);
        Assert.Equal("GET", ws.Field("http.request.method")!.DisplayValue);

        var sse = Run(FrameFixture.HttpSseResponseFrame());
        var stream = sse.Root.Find("sse");
        Assert.NotNull(stream);
        Assert.Contains("200", stream!.Summary, StringComparison.Ordinal);
        Assert.Contains("text/event-stream", stream.Field("http.content_type")!.DisplayValue, StringComparison.Ordinal);
    }

    private static DissectedPacket Run(byte[] frame, int linkType = 1)
    {
        var pool = new PacketBufferPool();
        var meta = new RawPacket(ReadOnlyMemory<byte>.Empty, LinkType: linkType, Timestamp: DateTimeOffset.UnixEpoch, SourceKind: CaptureSourceKind.File);
        using var buffer = pool.Rent(frame, meta);
        var pipeline = new DissectorPipeline(DissectionModule.CreateDefaultRegistry());
        return pipeline.Run(buffer, 1);
    }

    [Fact]
    public void TlsClientHello_DissectsThroughTcpToTls_WithSniAndAlpn()
    {
        var result = Run(FrameFixture.TlsClientHelloFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var tls = result.Root.Find("tls");
        Assert.NotNull(tls);
        Assert.Contains("Client Hello", tls!.Summary, StringComparison.Ordinal);
        Assert.Contains("example.com", tls.Summary, StringComparison.Ordinal);
        Assert.Contains("h2", tls.Summary, StringComparison.Ordinal);
        Assert.Contains("http/1.1", tls.Summary, StringComparison.Ordinal);
        Assert.Equal("Handshake (22)", tls.Field("tls.record.content_type")!.DisplayValue);
        Assert.Equal("TLS 1.0 (0x0301)", tls.Field("tls.record.version")!.DisplayValue);
        Assert.Equal("Client Hello (1)", tls.Field("tls.handshake.type")!.DisplayValue);
        Assert.Equal("example.com", tls.Field("tls.handshake.extensions_server_name")!.DisplayValue);
        Assert.Equal(2, tls.Fields.Count(field => field.FilterName == "tls.handshake.extensions_alpn_str"));
        Assert.Equal("h2", tls.Fields.First(field => field.FilterName == "tls.handshake.extensions_alpn_str").DisplayValue);
        Assert.Contains("TLS 1.3", tls.Field("tls.handshake.extensions_supported_version")!.DisplayValue, StringComparison.Ordinal);
        Assert.Equal(2, Convert.ToInt32(tls.Field("tls.handshake.cipher_suites_count")!.Value, System.Globalization.CultureInfo.InvariantCulture));
        Assert.NotNull(result.FlowKey);
        Assert.Equal(ProtocolId.Tcp, result.FlowKey!.Value.Transport);
        Assert.Equal(443, result.FlowKey.Value.DstPort);
    }

    [Fact]
    public void TlsApplicationData_IsTerminalRecordWithoutHandshake()
    {
        var result = Run(FrameFixture.TlsApplicationDataFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var tls = result.Root.Find("tls");
        Assert.NotNull(tls);
        Assert.Equal("Application Data", tls!.Summary);
        Assert.Equal("Application Data (23)", tls.Field("tls.record.content_type")!.DisplayValue);
        Assert.Equal("TLS 1.2 (0x0303)", tls.Field("tls.record.version")!.DisplayValue);
        Assert.Null(tls.Field("tls.handshake.type"));
    }

    [Fact]
    public void TlsTruncatedRecord_MarksPartialAndKeepsHeaderFields()
    {
        var result = Run(FrameFixture.TlsTruncatedRecordFrame());

        Assert.Equal(DissectionOutcome.Partial, result.Outcome);
        var tls = result.Root.Find("tls");
        Assert.NotNull(tls);
        Assert.Contains("截断", tls!.Summary, StringComparison.Ordinal);
        Assert.Equal("256", tls.Field("tls.record.length")!.DisplayValue);
        Assert.Equal("Application Data (23)", tls.Field("tls.record.content_type")!.DisplayValue);
    }

    [Fact]
    public void Http2Preface_DissectsSettingsAndHeadersWithStaticHpack()
    {
        var result = Run(FrameFixture.Http2PrefaceFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var http2 = result.Root.Find("http2");
        Assert.NotNull(http2);
        Assert.Contains("HEADERS", http2!.Summary, StringComparison.Ordinal);
        Assert.Contains("GET /", http2.Summary, StringComparison.Ordinal);
        Assert.Equal("SETTINGS (4)", http2.Field("http2.type")!.DisplayValue);
        var settings = http2.Fields.Where(field => field.FilterName == "http2.settings.value").ToList();
        Assert.Contains(settings, field => field.DisplayValue == "100");
        var names = http2.Fields.Where(field => field.FilterName == "http2.header.name").Select(field => field.DisplayValue).ToList();
        Assert.Equal(":method,:path,:authority", string.Join(',', names));
        var values = http2.Fields.Where(field => field.FilterName == "http2.header.value").Select(field => field.DisplayValue).ToList();
        Assert.Equal("GET,/,example.com", string.Join(',', values));
        Assert.NotNull(result.FlowKey);
        Assert.Equal(ProtocolId.Tcp, result.FlowKey!.Value.Transport);
        Assert.Equal(8080, result.FlowKey.Value.DstPort);
    }

    [Fact]
    public void Http2FramesWithoutPreface_StillDissectedAsHttp2()
    {
        // MITM 中途开始的 TLS 明文只有帧，没有 PRI 前言。
        var result = Run(FrameFixture.Http2FramesWithoutPreface());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var http2 = result.Root.Find("http2");
        Assert.NotNull(http2);
        Assert.Contains("HEADERS", http2!.Summary, StringComparison.Ordinal);
        Assert.Contains("GET /", http2.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public void WebSocketFrames_DecodeMaskedTextAndCloseCode()
    {
        var result = Run(FrameFixture.WebSocketFrames());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var ws = result.Root.Find("websocket");
        Assert.NotNull(ws);
        Assert.Equal("Text 5 B + Close 1000", ws!.Summary);
        var opcodes = ws.Fields.Where(field => field.FilterName == "websocket.opcode").Select(field => field.DisplayValue).ToList();
        Assert.Equal("Text (1),Close (8)", string.Join(',', opcodes));
        Assert.Equal("hello", ws.Field("websocket.text")!.DisplayValue);
        Assert.Equal("1000", ws.Field("websocket.close_code")!.DisplayValue);
        Assert.Equal("bye", ws.Field("websocket.close_reason")!.DisplayValue);
        Assert.Equal("1", ws.Field("websocket.masked")!.DisplayValue);
    }

    [Fact]
    public void StunBindingResponse_DecodesXorMappedAddress()
    {
        var result = Run(FrameFixture.StunBindingResponseFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var stun = result.Root.Find("stun");
        Assert.NotNull(stun);
        Assert.Equal("Binding", stun!.Field("stun.method")!.DisplayValue);
        Assert.Equal("Success", stun.Field("stun.class")!.DisplayValue);
        Assert.Equal("192.0.2.1:32853", stun.Field("stun.xor_mapped_address")!.DisplayValue);
    }

    [Fact]
    public void TurnAllocateSuccess_IsLabelledAsTurn()
    {
        var result = Run(FrameFixture.TurnAllocateSuccessFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var turn = result.Root.Find("turn");
        Assert.NotNull(turn);
        Assert.Equal("Allocate", turn!.Field("stun.method")!.DisplayValue);
        Assert.Equal("Success", turn.Field("stun.class")!.DisplayValue);
        Assert.Equal("600 s", turn.Field("stun.lifetime")!.DisplayValue);
        Assert.Equal("coturn", turn.Field("stun.software")!.DisplayValue);
    }

    [Fact]
    public void QuicInitial_DissectsLongHeaderFields()
    {
        var result = Run(FrameFixture.QuicInitialFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var quic = result.Root.Find("quic");
        Assert.NotNull(quic);
        Assert.Contains("Initial", quic!.Summary, StringComparison.Ordinal);
        Assert.Contains("QUIC v1", quic.Summary, StringComparison.Ordinal);
        Assert.Equal("0102030405060708", quic.Field("quic.dcid")!.DisplayValue);
        Assert.Equal("AABBCCDD", quic.Field("quic.scid")!.DisplayValue);
        Assert.Equal("Initial", quic.Field("quic.long_packet_type")!.DisplayValue);
        Assert.Equal("20", quic.Field("quic.payload_length")!.DisplayValue);
        Assert.Equal("0", quic.Field("quic.token_length")!.DisplayValue);
        Assert.NotNull(result.FlowKey);
        Assert.Equal(ProtocolId.Udp, result.FlowKey!.Value.Transport);
        Assert.Equal(443, result.FlowKey.Value.DstPort);
    }

    [Fact]
    public void QuicShortHeader_OnQuicPort_IsDissected()
    {
        var result = Run(FrameFixture.QuicShortHeaderFrame());

        Assert.Equal(DissectionOutcome.Complete, result.Outcome);
        var quic = result.Root.Find("quic");
        Assert.NotNull(quic);
        Assert.StartsWith("Short Header", quic!.Summary, StringComparison.Ordinal);
        Assert.False((bool)quic.Field("quic.header_form")!.Value!);
        Assert.Equal("4 字节", quic.Field("quic.packet_number_length")!.DisplayValue);
        Assert.Null(quic.Field("quic.version"));
    }

    [Fact]
    public void TruncatedTlsAndQuicPayloads_MarkPartialAndNeverThrow()
    {
        var tlsResult = Run(FrameFixture.TlsTruncatedRecordFrame());
        Assert.Equal(DissectionOutcome.Partial, tlsResult.Outcome);
        Assert.NotNull(tlsResult.Root.Find("tls"));

        var quicResult = Run(FrameFixture.QuicTruncatedFrame());
        Assert.Equal(DissectionOutcome.Partial, quicResult.Outcome);
        var quic = quicResult.Root.Find("quic");
        Assert.NotNull(quic);
        Assert.Contains("截断", quic!.Summary, StringComparison.Ordinal);

        var garbage = new byte[] { 0xFF, 0x00, 0x13, 0x37, 0x42, 0x00, 0x08, 0x00, 0x45, 0x00, 0x00 };
        var garbageResult = Run(garbage);
        Assert.NotNull(garbageResult.Root);
        Assert.True(Enum.IsDefined(garbageResult.Outcome));
    }
}

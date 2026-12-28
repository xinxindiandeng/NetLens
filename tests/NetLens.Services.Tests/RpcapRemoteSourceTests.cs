namespace NetLens.Services.Tests;

using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;
using NetLens.Modules.Remote;
using Xunit;

/// <summary>
/// rpcap 远程抓包源（F10）：以假 rpcapd（本地 TCP 回放协议帧）验证认证、枚举/打开接口、抓包读取与错误结构化。
/// </summary>
public sealed class RpcapRemoteSourceTests
{
    [Fact]
    public async Task RpcapCaptureSource_OpenAndRead_YieldsPacketsFromDaemon()
    {
        var ct = TestContext.Current.CancellationToken;
        var payload = new byte[] { 0xAA, 0xBB, 0xCC, 0xDD };
        await using var daemon = FakeRpcapDaemon.Start(authOk: true, failOnCapture: false, packets: [payload], ct);
        var source = new RpcapCaptureSource(new RpcapOptions("127.0.0.1", daemon.Port));

        await source.OpenAsync(new CaptureOpenOptions(), ct);
        Assert.Equal(CaptureSourceKind.Rpcap, source.Kind);

        var packets = new List<RawPacket>();
        await foreach (var packet in source.ReadAsync(ct))
        {
            packets.Add(packet);
        }

        var single = Assert.Single(packets);
        Assert.Equal(payload, single.Data.ToArray());
        Assert.Equal(CaptureSourceKind.Rpcap, single.SourceKind);
        Assert.Equal(1, single.LinkType);
        Assert.Equal(payload.Length, single.OriginalLength);
        Assert.Equal(1767225600, single.Timestamp.ToUnixTimeSeconds());
        Assert.Equal(500, single.Timestamp.Millisecond);
        Assert.Equal("eth0", daemon.OpenedInterface);

        await source.CloseAsync(ct);
        var statistics = source.GetStatistics();
        Assert.Equal(1, statistics.PacketsCaptured);
        Assert.Equal(payload.Length, statistics.BytesCaptured);
        await source.DisposeAsync();
    }

    [Fact]
    public async Task RpcapCaptureSource_Open_WithRejectedAuthentication_ReturnsStructuredError()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var daemon = FakeRpcapDaemon.Start(authOk: false, failOnCapture: false, packets: [], ct);
        var source = new RpcapCaptureSource(new RpcapOptions("127.0.0.1", daemon.Port, User: "root", Password: "bad"));

        var error = await Assert.ThrowsAsync<NetLensException>(async () => await source.OpenAsync(new CaptureOpenOptions(), ct));

        Assert.Equal("remote.rpcap.auth_failed", error.Code);
        Assert.Equal(ErrorKind.Permission, error.Error.Kind);
        Assert.Contains("rpcapd 拒绝认证", error.Error.Message, StringComparison.Ordinal);
        await source.DisposeAsync();
    }

    [Fact]
    public async Task RpcapCaptureSource_Read_SurfacesServerError()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var daemon = FakeRpcapDaemon.Start(authOk: true, failOnCapture: true, packets: [], ct);
        var source = new RpcapCaptureSource(new RpcapOptions("127.0.0.1", daemon.Port));

        await source.OpenAsync(new CaptureOpenOptions(), ct);
        var error = await Assert.ThrowsAsync<NetLensException>(async () =>
        {
            await foreach (var _ in source.ReadAsync(ct))
            {
            }
        });

        Assert.Equal("remote.rpcap.read_failed", error.Code);
        Assert.Contains("抓包过程中", error.Error.Message, StringComparison.Ordinal);
        await source.DisposeAsync();
    }

    /// <summary>假 rpcapd：控制连接走完整命令序列，START 后按 STARTCAP_REPLY 回报的数据端口回放 PACKET 帧。</summary>
    private sealed class FakeRpcapDaemon : IAsyncDisposable
    {
        private readonly TcpListener _control;
        private readonly TcpListener _data;
        private readonly CancellationToken _ct;
        private readonly bool _authOk;
        private readonly bool _failOnCapture;
        private readonly IReadOnlyList<byte[]> _packets;
        private readonly Task _serve;

        private FakeRpcapDaemon(bool authOk, bool failOnCapture, IReadOnlyList<byte[]> packets, CancellationToken ct)
        {
            _authOk = authOk;
            _failOnCapture = failOnCapture;
            _packets = packets;
            _ct = ct;
            _control = new TcpListener(IPAddress.Loopback, 0);
            _control.Start();
            _data = new TcpListener(IPAddress.Loopback, 0);
            _data.Start();
            _serve = Task.Run(ServeAsync, CancellationToken.None);
        }

        public static FakeRpcapDaemon Start(bool authOk, bool failOnCapture, IReadOnlyList<byte[]> packets, CancellationToken ct) =>
            new(authOk, failOnCapture, packets, ct);

        public int Port => ((IPEndPoint)_control.LocalEndpoint).Port;

        public string? OpenedInterface { get; private set; }

        public async ValueTask DisposeAsync()
        {
            _control.Stop();
            _data.Stop();
            await _serve;
        }

        private async Task ServeAsync()
        {
            try
            {
                using var control = await _control.AcceptTcpClientAsync(_ct);
                var stream = control.GetStream();
                while (true)
                {
                    var header = new byte[8];
                    if (!await ReadExactAsync(stream, header, _ct))
                    {
                        return;
                    }

                    var plen = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4));
                    var payload = new byte[plen];
                    if (plen > 0 && !await ReadExactAsync(stream, payload, _ct))
                    {
                        return;
                    }

                    switch (header[1])
                    {
                        case 8: // AUTH_REQ
                            if (!_authOk)
                            {
                                await WriteFrameAsync(stream, 1, 1, Encoding.ASCII.GetBytes("Authentication failed"), _ct);
                                return;
                            }

                            await WriteFrameAsync(stream, 0x88, 0, ReadOnlyMemory<byte>.Empty, _ct);
                            break;
                        case 2: // FINDALLIF_REQ
                            await WriteFrameAsync(stream, 0x82, 0, BuildInterfaceReply("eth0"), _ct);
                            break;
                        case 3: // OPEN_REQ
                            OpenedInterface = Encoding.UTF8.GetString(payload);
                            var open = new byte[8];
                            BinaryPrimitives.WriteInt32BigEndian(open, 1);
                            await WriteFrameAsync(stream, 0x83, 0, open, _ct);
                            break;
                        case 4: // STARTCAP_REQ
                            var start = new byte[8];
                            BinaryPrimitives.WriteInt32BigEndian(start, 65536);
                            BinaryPrimitives.WriteUInt16BigEndian(start.AsSpan(4), (ushort)((IPEndPoint)_data.LocalEndpoint).Port);
                            await WriteFrameAsync(stream, 0x84, 0, start, _ct);
                            await StreamPacketsAsync();
                            break;
                        case 9: // STATS_REQ
                            await WriteFrameAsync(stream, 0x89, 0, new byte[16], _ct);
                            break;
                        case 10: // ENDCAP_REQ
                            await WriteFrameAsync(stream, 0x8A, 0, ReadOnlyMemory<byte>.Empty, _ct);
                            break;
                        case 6: // CLOSE
                            return;
                    }
                }
            }
            catch (Exception ex) when (ex is SocketException or IOException or ObjectDisposedException or OperationCanceledException)
            {
                // 测试收尾：监听器释放或连接关闭属于正常结束。
            }
        }

        private async Task StreamPacketsAsync()
        {
            using var data = await _data.AcceptTcpClientAsync(_ct);
            var stream = data.GetStream();
            if (_failOnCapture)
            {
                await WriteFrameAsync(stream, 1, 1, Encoding.ASCII.GetBytes("Capture stopped"), _ct);
                return;
            }

            foreach (var packet in _packets)
            {
                var frame = new byte[20 + packet.Length];
                BinaryPrimitives.WriteUInt32BigEndian(frame, 1767225600); // 2026-01-01T00:00:00Z
                BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(4), 500000);
                BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(8), (uint)packet.Length);
                BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(12), (uint)packet.Length);
                BinaryPrimitives.WriteUInt32BigEndian(frame.AsSpan(16), 1);
                packet.CopyTo(frame, 20);
                await WriteFrameAsync(stream, 7, 0, frame, _ct);
            }
        }

        private static byte[] BuildInterfaceReply(string name)
        {
            var nameBytes = Encoding.UTF8.GetBytes(name);
            var payload = new byte[2 + 12 + nameBytes.Length];
            BinaryPrimitives.WriteUInt16BigEndian(payload, 1);
            BinaryPrimitives.WriteUInt16BigEndian(payload.AsSpan(2), (ushort)nameBytes.Length);
            nameBytes.CopyTo(payload, 14);
            return payload;
        }

        private static async Task WriteFrameAsync(NetworkStream stream, byte type, ushort value, ReadOnlyMemory<byte> payload, CancellationToken ct)
        {
            var buffer = new byte[8 + payload.Length];
            buffer[1] = type;
            BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(2), value);
            BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(4), (uint)payload.Length);
            payload.CopyTo(buffer.AsMemory(8));
            await stream.WriteAsync(buffer, ct);
        }

        private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken ct)
        {
            var total = 0;
            while (total < buffer.Length)
            {
                var read = await stream.ReadAsync(buffer.AsMemory(total), ct);
                if (read == 0)
                {
                    return false;
                }

                total += read;
            }

            return true;
        }
    }
}

namespace NetLens.Services.Tests;

using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using NetLens.Services.Toolbox;
using Xunit;

/// <summary>协议工具箱新增工具自检：链路 / 网络 / DNS / TLS / HTTP / WS / JSON-RPC 共 20 项（TUL-1001）。</summary>
public sealed class ProtocolToolboxExtraTests
{
    [Fact]
    public void Vlan_SplitsPcpDeiAndVid()
    {
        var result = ProtocolToolbox.Execute("vlan", "2064");
        Assert.Contains("PCP（优先级）：1", result, StringComparison.Ordinal);
        Assert.Contains("DEI（丢弃合格）：0", result, StringComparison.Ordinal);
        Assert.Contains("VID（VLAN ID）：100", result, StringComparison.Ordinal);

        var withTpid = ProtocolToolbox.Execute("vlan", "81002064");
        Assert.Contains("TPID：0x8100（802.1Q）", withTpid, StringComparison.Ordinal);
        Assert.Contains("VID（VLAN ID）：100", withTpid, StringComparison.Ordinal);

        var bad = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("vlan", "20"));
        Assert.Contains("2 B", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EtherType_LooksUpByValueAndName()
    {
        Assert.Contains("IPv4", ProtocolToolbox.Execute("ethertype", "0x0800"), StringComparison.Ordinal);
        Assert.Contains("IPv6", ProtocolToolbox.Execute("ethertype", "86DD"), StringComparison.Ordinal);
        Assert.Contains("0x0806", ProtocolToolbox.Execute("ethertype", "ARP"), StringComparison.Ordinal);
        Assert.Contains("本地表未收录", ProtocolToolbox.Execute("ethertype", "0x1234"), StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("ethertype", "zzzz"));
    }

    [Fact]
    public void Oui_ReportsVendorAndFlags()
    {
        var apple = ProtocolToolbox.Execute("oui", "A4:B1:C1:0E:7D:22");
        Assert.Contains("厂商：Apple, Inc.", apple, StringComparison.Ordinal);
        Assert.Contains("单播（I/G=0）", apple, StringComparison.Ordinal);
        Assert.Contains("全局唯一（U/L=0", apple, StringComparison.Ordinal);

        var multicast = ProtocolToolbox.Execute("oui", "01:00:5E:00:00:01");
        Assert.Contains("组播", multicast, StringComparison.Ordinal);

        var local = ProtocolToolbox.Execute("oui", "02-11-22-33-44-55");
        Assert.Contains("本地管理（U/L=1", local, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("oui", "ZZ:11"));
    }

    [Fact]
    public void Subnet_ComputesNetworkBroadcastAndRange()
    {
        var result = ProtocolToolbox.Execute("subnet", "192.168.1.24/24");
        Assert.Contains("网络地址：192.168.1.0", result, StringComparison.Ordinal);
        Assert.Contains("广播地址：192.168.1.255", result, StringComparison.Ordinal);
        Assert.Contains("子网掩码：255.255.255.0（/24）", result, StringComparison.Ordinal);
        Assert.Contains("可用范围：192.168.1.1 – 192.168.1.254（254 个）", result, StringComparison.Ordinal);
        Assert.Contains("私有地址（RFC 1918）", result, StringComparison.Ordinal);

        var slash31 = ProtocolToolbox.Execute("subnet", "10.0.0.4/31");
        Assert.Contains("（2 个）", slash31, StringComparison.Ordinal);
        Assert.Contains("RFC 3021", slash31, StringComparison.Ordinal);

        var slash32 = ProtocolToolbox.Execute("subnet", "8.8.8.8/32");
        Assert.Contains("（1 个）", slash32, StringComparison.Ordinal);
        Assert.Contains("公网地址", slash32, StringComparison.Ordinal);

        var slash12 = ProtocolToolbox.Execute("subnet", "172.16.5.1/12");
        Assert.Contains("网络地址：172.16.0.0", slash12, StringComparison.Ordinal);
        Assert.Contains("广播地址：172.31.255.255", slash12, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("subnet", "192.168.1.1"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("subnet", "::1/128"));
    }

    [Fact]
    public void Icmp_LooksUpTypeAndCode()
    {
        Assert.Contains("Echo Request", ProtocolToolbox.Execute("icmp", "8/0"), StringComparison.Ordinal);
        var unreachable = ProtocolToolbox.Execute("icmp", "3/3");
        Assert.Contains("目的不可达", unreachable, StringComparison.Ordinal);
        Assert.Contains("端口不可达", unreachable, StringComparison.Ordinal);
        Assert.Contains("TTL 传输超时", ProtocolToolbox.Execute("icmp", "11"), StringComparison.Ordinal);
        Assert.Contains("未知类型", ProtocolToolbox.Execute("icmp", "99/0"), StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("icmp", "abc"));
    }

    [Fact]
    public void Frag_ConvertsFieldToByteOffset()
    {
        var result = ProtocolToolbox.Execute("frag", "185");
        Assert.Contains("字节偏移：1480 B（185 × 8）", result, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("frag", "8192"));
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("frag", "-1"));
    }

    [Fact]
    public void Rtt_ComputesFromHandshakeTimes()
    {
        var result = ProtocolToolbox.Execute("rtt", "12 24 26");
        Assert.Contains("RTT（t2 − t1）：12 ms", result, StringComparison.Ordinal);
        Assert.Contains("对端处理 / 排队（t3 − t2）：2 ms", result, StringComparison.Ordinal);
        Assert.Contains("握手总耗时（t3 − t1）：14 ms", result, StringComparison.Ordinal);

        var two = ProtocolToolbox.Execute("rtt", "12 24");
        Assert.Contains("RTT（t2 − t1）：12 ms", two, StringComparison.Ordinal);
        Assert.DoesNotContain("对端处理", two, StringComparison.Ordinal);

        var bad = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("rtt", "24 12"));
        Assert.Contains("不能早于", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void DnsType_DecodesRecordTypes()
    {
        Assert.Contains("A：IPv4 地址", ProtocolToolbox.Execute("dnstype", "1"), StringComparison.Ordinal);
        Assert.Contains("AAAA：IPv6 地址", ProtocolToolbox.Execute("dnstype", "28"), StringComparison.Ordinal);
        Assert.Contains("HTTPS：HTTPS 服务绑定", ProtocolToolbox.Execute("dnstype", "0x41"), StringComparison.Ordinal);
        Assert.Contains("本地表未收录", ProtocolToolbox.Execute("dnstype", "9999"), StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("dnstype", "abc"));
    }

    [Fact]
    public void DnsFlag_SplitsBits()
    {
        var response = ProtocolToolbox.Execute("dnsflag", "0x8180");
        Assert.Contains("QR = 1 → 响应", response, StringComparison.Ordinal);
        Assert.Contains("RD = 1（期望递归）", response, StringComparison.Ordinal);
        Assert.Contains("RA = 1（服务器支持递归）", response, StringComparison.Ordinal);
        Assert.Contains("RCODE = 0 → NOERROR", response, StringComparison.Ordinal);

        var failure = ProtocolToolbox.Execute("dnsflag", "0x0002");
        Assert.Contains("QR = 0 → 查询", failure, StringComparison.Ordinal);
        Assert.Contains("RCODE = 2 → SERVFAIL", failure, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("dnsflag", "0x12345"));
    }

    [Fact]
    public void Cert_ParsesPemAndBase64Der()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=netlens.test, O=NetLens", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName("example.test");
        san.AddIpAddress(IPAddress.Parse("10.0.0.1"));
        request.CertificateExtensions.Add(san.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        using var certificate = request.CreateSelfSigned(
            new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero));

        var pem = ProtocolToolbox.Execute("cert", certificate.ExportCertificatePem());
        Assert.Contains("CN=netlens.test", pem, StringComparison.Ordinal);
        Assert.Contains("2026-01-01 00:00:00 UTC", pem, StringComparison.Ordinal);
        Assert.Contains("2027-01-01 00:00:00 UTC", pem, StringComparison.Ordinal);
        Assert.Contains("DNS:example.test", pem, StringComparison.Ordinal);
        Assert.Contains("IP:10.0.0.1", pem, StringComparison.Ordinal);
        Assert.Contains("2048 位", pem, StringComparison.Ordinal);
        Assert.Contains("自签名证书", pem, StringComparison.Ordinal);

        var der = ProtocolToolbox.Execute("cert", Convert.ToBase64String(certificate.RawData));
        Assert.Contains("CN=netlens.test", der, StringComparison.Ordinal);

        var bad = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("cert", "not-a-cert"));
        Assert.Contains("Base64", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Sni_ExtractsFromClientHelloWithOrWithoutFrameHeader()
    {
        var record = BuildClientHelloRecord("example.com");
        var result = ProtocolToolbox.Execute("sni", ProtocolToolbox.ToHex(record));
        Assert.Contains("SNI：example.com", result, StringComparison.Ordinal);
        Assert.Contains("ALPN：h2, http/1.1", result, StringComparison.Ordinal);
        Assert.Contains("TLS 1.3 (0x0304)", result, StringComparison.Ordinal);
        Assert.Contains("TLS 1.2 (0x0303)", result, StringComparison.Ordinal);

        // 前面带 12 B 伪帧头：仍能扫描到 ClientHello
        var withHeader = new byte[12 + record.Length];
        record.CopyTo(withHeader, 12);
        var scanned = ProtocolToolbox.Execute("sni", ProtocolToolbox.ToHex(withHeader));
        Assert.Contains("记录偏移 12", scanned, StringComparison.Ordinal);
        Assert.Contains("SNI：example.com", scanned, StringComparison.Ordinal);

        var bad = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("sni", "16030100"));
        Assert.Contains("ClientHello", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyLog_ValidatesLinesAndNeverEchoesSecret()
    {
        var secret = new string('A', 96);
        var random = new string('B', 64);
        var text = $"# comment\nCLIENT_RANDOM {random} {secret}\nBOGUS {random} {secret}\n";
        var result = ProtocolToolbox.Execute("keylog", text);

        Assert.Contains("第 1 行：CLIENT_RANDOM", result, StringComparison.Ordinal);
        Assert.Contains("密钥：已隐藏（48 B，长度符合）", result, StringComparison.Ordinal);
        Assert.Contains("结论：有效", result, StringComparison.Ordinal);
        Assert.Contains("未知标签", result, StringComparison.Ordinal);
        Assert.Contains("汇总：有效 1 行，无效 1 行", result, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, result, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("keylog", "   \n# only comment"));
    }

    [Fact]
    public void QuicVersion_DecodesStandardDraftAndGrease()
    {
        Assert.Contains("QUIC v1（RFC 9000）", ProtocolToolbox.Execute("quicver", "0x00000001"), StringComparison.Ordinal);
        Assert.Contains("QUIC v2（RFC 9369）", ProtocolToolbox.Execute("quicver", "0x6b3343cf"), StringComparison.Ordinal);
        Assert.Contains("QUIC v1", ProtocolToolbox.Execute("quicver", "v1"), StringComparison.Ordinal);
        var draft = ProtocolToolbox.Execute("quicver", "0xff00001d");
        Assert.Contains("draft-29", draft, StringComparison.Ordinal);
        Assert.Contains("草案版本", draft, StringComparison.Ordinal);
        Assert.Contains("draft-29", ProtocolToolbox.Execute("quicver", "draft-29"), StringComparison.Ordinal);
        Assert.Contains("GREASE", ProtocolToolbox.Execute("quicver", "0x0a0a0a0a"), StringComparison.Ordinal);
        Assert.Contains("未知版本", ProtocolToolbox.Execute("quicver", "0x12345678"), StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("quicver", "xyz"));
    }

    [Fact]
    public void Jwt_DecodesHeaderAndPayloadWithoutVerifying()
    {
        var token = Base64Url("{\"alg\":\"HS256\",\"typ\":\"JWT\"}") + "." + Base64Url("{\"sub\":\"1234567890\",\"admin\":true}") + ".c2ln";
        var result = ProtocolToolbox.Execute("jwt", token);
        Assert.Contains("\"alg\": \"HS256\"", result, StringComparison.Ordinal);
        Assert.Contains("\"sub\": \"1234567890\"", result, StringComparison.Ordinal);
        Assert.Contains("签名：3 B（仅展示长度，本地不验签）", result, StringComparison.Ordinal);

        var none = ProtocolToolbox.Execute("jwt", Base64Url("{\"alg\":\"none\"}") + "." + Base64Url("{\"sub\":\"x\"}") + ".");
        Assert.Contains("alg=none 表示未签名", none, StringComparison.Ordinal);

        var twoParts = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("jwt", "a.b"));
        Assert.Contains("3 段", twoParts.Message, StringComparison.Ordinal);
        var jwe = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("jwt", "a.b.c.d.e"));
        Assert.Contains("JWE", jwe.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Cookie_ParsesRequestHeaderAndSetCookie()
    {
        var header = ProtocolToolbox.Execute("cookie", "sid=abc123; theme=dark; token=a=b");
        Assert.Contains("Cookie（3 项）", header, StringComparison.Ordinal);
        Assert.Contains("sid = abc123", header, StringComparison.Ordinal);
        Assert.Contains("token = a=b", header, StringComparison.Ordinal);

        var setCookie = ProtocolToolbox.Execute("cookie", "sid=abc123; Path=/; HttpOnly; Secure; SameSite=Lax; Max-Age=3600; Domain=example.com");
        Assert.Contains("Set-Cookie：sid=abc123", setCookie, StringComparison.Ordinal);
        Assert.Contains("Path = /（作用路径）", setCookie, StringComparison.Ordinal);
        Assert.Contains("HttpOnly（禁止脚本读取）", setCookie, StringComparison.Ordinal);
        Assert.Contains("Secure（仅 HTTPS 发送）", setCookie, StringComparison.Ordinal);
        Assert.Contains("SameSite = Lax", setCookie, StringComparison.Ordinal);
        Assert.Contains("Max-Age = 3600", setCookie, StringComparison.Ordinal);
        Assert.Contains("Domain = example.com", setCookie, StringComparison.Ordinal);

        var hostPrefix = ProtocolToolbox.Execute("cookie", "Set-Cookie: __Host-sid=1; Secure; Path=/");
        Assert.Contains("__Host- 前缀", hostPrefix, StringComparison.Ordinal);

        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("cookie", "not-a-pair"));
    }

    [Fact]
    public void Curl_GeneratesCommandAndRedactsSensitiveHeaders()
    {
        var request = "GET /path?x=1 HTTP/1.1\r\nHost: example.com\r\nUser-Agent: curl/8\r\nAuthorization: Bearer secret-token\r\nCookie: a=b\r\nAccept: */*\r\n\r\n";
        var result = ProtocolToolbox.Execute("curl", request);
        Assert.Contains("curl -X GET 'http://example.com/path?x=1'", result, StringComparison.Ordinal);
        Assert.Contains("-H 'User-Agent: curl/8'", result, StringComparison.Ordinal);
        Assert.Contains("-H 'Authorization: <已脱敏>'", result, StringComparison.Ordinal);
        Assert.Contains("-H 'Cookie: <已脱敏>'", result, StringComparison.Ordinal);
        Assert.Contains("已脱敏的请求头：Authorization、Cookie", result, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", result, StringComparison.Ordinal);
        Assert.DoesNotContain("Host: example.com", result, StringComparison.Ordinal);

        var post = ProtocolToolbox.Execute("curl", "POST /api HTTP/1.1\nHost: api.test:8080\nContent-Type: application/json\n\n{\"a\":1}");
        Assert.Contains("curl -X POST 'http://api.test:8080/api'", post, StringComparison.Ordinal);
        Assert.Contains("--data-raw '{\"a\":1}'", post, StringComparison.Ordinal);

        var missingHost = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("curl", "GET / HTTP/1.1\nAccept: */*"));
        Assert.Contains("Host", missingHost.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Http2Frame_ParsesSettingsHeadersAndErrors()
    {
        var settings = ProtocolToolbox.Execute("h2", "000006040000000000000300000064");
        Assert.Contains("长度：6 B", settings, StringComparison.Ordinal);
        Assert.Contains("类型：0x04 → SETTINGS", settings, StringComparison.Ordinal);
        Assert.Contains("流 ID：0（连接级帧）", settings, StringComparison.Ordinal);
        Assert.Contains("MAX_CONCURRENT_STREAMS = 100", settings, StringComparison.Ordinal);

        var headers = ProtocolToolbox.Execute("h2", "000003010500000001828441");
        Assert.Contains("类型：0x01 → HEADERS", headers, StringComparison.Ordinal);
        Assert.Contains("END_STREAM | END_HEADERS", headers, StringComparison.Ordinal);
        Assert.Contains("流 ID：1（客户端发起）", headers, StringComparison.Ordinal);

        var rst = ProtocolToolbox.Execute("h2", "00000403000000000100000008");
        Assert.Contains("CANCEL（8）", rst, StringComparison.Ordinal);

        var goAway = ProtocolToolbox.Execute("h2", "0000080700000000000000000100000000");
        Assert.Contains("最后处理的流 ID：1", goAway, StringComparison.Ordinal);
        Assert.Contains("NO_ERROR（0）", goAway, StringComparison.Ordinal);

        var truncated = ProtocolToolbox.Execute("h2", "00000A00000000000141");
        Assert.Contains("输入被截断", truncated, StringComparison.Ordinal);

        var bad = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("h2", "0102"));
        Assert.Contains("9 B", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WsFrame_ParsesMaskedAndUnmaskedText()
    {
        var plain = ProtocolToolbox.Execute("wsframe", "81 05 48 65 6C 6C 6F");
        Assert.Contains("FIN：1（最终帧）", plain, StringComparison.Ordinal);
        Assert.Contains("Text（文本帧）", plain, StringComparison.Ordinal);
        Assert.Contains("MASK：0", plain, StringComparison.Ordinal);
        Assert.Contains("文本：Hello", plain, StringComparison.Ordinal);

        var masked = ProtocolToolbox.Execute("wsframe", "81 85 37 FA 21 3D 7F 9F 4D 51 58");
        Assert.Contains("MASK：1（客户端→服务端必须掩码）", masked, StringComparison.Ordinal);
        Assert.Contains("掩码键：37 FA 21 3D", masked, StringComparison.Ordinal);
        Assert.Contains("载荷（已解掩码）：48 65 6C 6C 6F", masked, StringComparison.Ordinal);
        Assert.Contains("文本：Hello", masked, StringComparison.Ordinal);

        var close = ProtocolToolbox.Execute("wsframe", "88 00");
        Assert.Contains("Close（关闭连接）", close, StringComparison.Ordinal);
        Assert.Contains("载荷：（空）", close, StringComparison.Ordinal);

        var bad = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("wsframe", "81"));
        Assert.Contains("2 B", bad.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void WsMask_RestoresPlaintext()
    {
        var result = ProtocolToolbox.Execute("wsmask", "37 FA 21 3D 7F 9F 4D 51 58");
        Assert.Contains("掩码：37 FA 21 3D", result, StringComparison.Ordinal);
        Assert.Contains("还原后 Hex：48 65 6C 6C 6F", result, StringComparison.Ordinal);
        Assert.Contains("还原后文本：Hello", result, StringComparison.Ordinal);
        Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("wsmask", "010203"));
    }

    [Fact]
    public void JsonRpc_ValidatesRequestsNotificationsAndResponses()
    {
        var request = ProtocolToolbox.Execute("jsonrpc", "{\"jsonrpc\":\"2.0\",\"method\":\"eth_blockNumber\",\"params\":[],\"id\":1}");
        Assert.Contains("结论：有效（JSON-RPC 2.0 请求）", request, StringComparison.Ordinal);
        Assert.Contains("方法：eth_blockNumber", request, StringComparison.Ordinal);
        Assert.Contains("ID：1（数字）", request, StringComparison.Ordinal);
        Assert.Contains("参数：数组（0 项）", request, StringComparison.Ordinal);

        var notification = ProtocolToolbox.Execute("jsonrpc", "{\"jsonrpc\":\"2.0\",\"method\":\"notify\"}");
        Assert.Contains("通知（Notification，不期望响应）", notification, StringComparison.Ordinal);

        var success = ProtocolToolbox.Execute("jsonrpc", "{\"jsonrpc\":\"2.0\",\"result\":42,\"id\":1}");
        Assert.Contains("成功响应（Result Response）", success, StringComparison.Ordinal);
        Assert.Contains("结果类型：数字", success, StringComparison.Ordinal);

        var failure = ProtocolToolbox.Execute("jsonrpc", "{\"jsonrpc\":\"2.0\",\"error\":{\"code\":-32601,\"message\":\"Method not found\"},\"id\":\"abc\"}");
        Assert.Contains("错误响应（Error Response）", failure, StringComparison.Ordinal);
        Assert.Contains("错误码：-32601", failure, StringComparison.Ordinal);
        Assert.Contains("错误信息：Method not found", failure, StringComparison.Ordinal);
        Assert.Contains("ID：\"abc\"（字符串）", failure, StringComparison.Ordinal);

        var invalid = ProtocolToolbox.Execute("jsonrpc", "{\"jsonrpc\":\"1.0\",\"method\":123,\"id\":{}}");
        Assert.Contains("结论：无效", invalid, StringComparison.Ordinal);
        Assert.Contains("method 必须是非空字符串", invalid, StringComparison.Ordinal);

        var both = ProtocolToolbox.Execute("jsonrpc", "{\"jsonrpc\":\"2.0\",\"result\":1,\"error\":{\"code\":1,\"message\":\"x\"},\"id\":1}");
        Assert.Contains("只能包含 result 或 error 之一", both, StringComparison.Ordinal);

        Assert.Contains("顶层必须是 JSON 对象", ProtocolToolbox.Execute("jsonrpc", "[1,2]"), StringComparison.Ordinal);
        var badJson = Assert.Throws<FormatException>(() => ProtocolToolbox.Execute("jsonrpc", "{"));
        Assert.Contains("JSON 解析失败", badJson.Message, StringComparison.Ordinal);
    }

    private static string Base64Url(string text) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] BuildClientHelloRecord(string host)
    {
        var body = new List<byte>();
        body.AddRange([0x03, 0x03]);                       // 客户端版本 TLS 1.2
        body.AddRange(new byte[32]);                       // random
        body.Add(0x00);                                    // session id 长度 0
        body.AddRange([0x00, 0x04, 0x13, 0x01, 0xC0, 0x2B]); // 两个密码套件
        body.AddRange([0x01, 0x00]);                       // 压缩方法：null

        var extensions = new List<byte>();
        var hostBytes = Encoding.ASCII.GetBytes(host);
        var sniData = new List<byte>();
        var sniListLength = 3 + hostBytes.Length;
        sniData.AddRange([(byte)(sniListLength >> 8), (byte)sniListLength, 0x00, (byte)(hostBytes.Length >> 8), (byte)hostBytes.Length]);
        sniData.AddRange(hostBytes);
        AddExtension(extensions, 0x0000, sniData);

        var alpnData = new List<byte> { 0x00, 0x0C, 0x02, (byte)'h', (byte)'2', 0x08, (byte)'h', (byte)'t', (byte)'t', (byte)'p', (byte)'/', (byte)'1', (byte)'.', (byte)'1' };
        AddExtension(extensions, 0x0010, alpnData);

        AddExtension(extensions, 0x002B, [0x04, 0x03, 0x04, 0x03, 0x03]);
        body.AddRange([(byte)(extensions.Count >> 8), (byte)extensions.Count]);
        body.AddRange(extensions);

        var handshake = new List<byte> { 0x01, (byte)(body.Count >> 16), (byte)(body.Count >> 8), (byte)body.Count };
        handshake.AddRange(body);
        var record = new List<byte> { 0x16, 0x03, 0x01, (byte)(handshake.Count >> 8), (byte)handshake.Count };
        record.AddRange(handshake);
        return [.. record];
    }

    private static void AddExtension(List<byte> extensions, ushort type, List<byte> data)
    {
        extensions.AddRange([(byte)(type >> 8), (byte)type, (byte)(data.Count >> 8), (byte)data.Count]);
        extensions.AddRange(data);
    }
}

namespace NetLens.Services.Toolbox;

/// <summary>协议工具清单：先声明全部工具，只有 <see cref="ProtocolToolDefinition.Implemented"/> 为真的能执行（TUL-1001）。</summary>
public static class ProtocolToolCatalog
{
    private static readonly ProtocolToolDefinition[] Definitions =
    [
        // —— 已实现（本地纯计算，不上传、不联网） ——
        new("hex", "custom", "Hex ↔ 文本", "任意字节与文本互转（自动判别方向）", true),
        new("base64", "custom", "Base64 编解码", "输入 Base64 解码，输入普通文本则编码", true),
        new("url", "http", "URL 解析/编解码", "输入 URL 或百分号编码串，自动解码并拆解", true),
        new("json", "http", "JSON 美化", "粘贴 JSON，输出两空格缩进结果", true),
        new("checksum", "tcpudp", "TCP/UDP 校验和", "输入载荷 Hex，计算 16 位反码和（未含伪首部）", true),
        new("port", "tcpudp", "端口服务查询", "输入端口号（如 443），查服务名与常见用途", true),
        new("suite", "tls", "TLS 套件 / QUIC 版本", "输入 0x1301 等套件号或 QUIC 版本号查名称", true),
        new("dnsname", "dns", "域名编码", "输入域名输出 DNS 标签编码；输入 Hex 则反向解码", true),
        new("ipv4", "ip", "IPv4 头解析", "输入 IPv4 头 Hex（≥20 B），解析字段并校验头校验和", true),
        new("arp", "link", "ARP 报文解析", "输入 ARP 载荷 Hex（28 B），解析操作码/发送方/目标", true),
        new("vlan", "link", "VLAN 标签解析", "输入 802.1Q TCI 十六进制（如 2064）拆 PCP/DEI/VID", true),
        new("ethertype", "link", "EtherType 查询", "输入 EtherType（如 0x0800 / 0x86DD）或协议名查表", true),
        new("oui", "link", "MAC OUI 厂商", "输入 MAC（如 A4:B1:C1:0E:7D:22）查前 3 字节厂商与位标志", true),
        new("subnet", "ip", "子网计算", "输入 IP/前缀（如 192.168.1.24/24）算网络/广播/可用范围", true),
        new("icmp", "ip", "ICMP 类型码", "输入 type/code（如 3/3、8/0）查含义", true),
        new("frag", "ip", "分片偏移换算", "输入分片偏移字段值（0–8191）换算字节偏移", true),
        new("rtt", "tcpudp", "RTT 估算", "输入三次握手时间（ms，空格分隔：SYN SYN-ACK ACK）估算 RTT", true),
        new("dnstype", "dns", "记录类型解码", "输入类型值（1 A / 28 AAAA / 65 HTTPS）", true),
        new("dnsflag", "dns", "标志位解析", "输入 DNS flags（如 0x8180）拆位", true),
        new("cert", "tls", "证书解析", "粘贴 PEM 证书或 Base64 DER 解析主题/有效期/SAN", true),
        new("sni", "tls", "SNI 提取", "粘贴 ClientHello Hex（可含整帧）提取 SNI/ALPN/版本", true),
        new("keylog", "tls", "密钥日志校验", "粘贴 SSLKEYLOGFILE 行校验标签与长度（不回显密钥）", true),
        new("quicver", "quic", "QUIC 版本", "输入版本号（如 0x00000001 / 0x6b3343cf）查标准/草案", true),
        new("jwt", "http", "JWT 解码", "输入 token 解出 header/payload（不校验签名）", true),
        new("cookie", "http", "Cookie 解析", "输入 Cookie 头拆键值，或 Set-Cookie 解析属性", true),
        new("curl", "http", "生成 curl", "粘贴 HTTP 请求报文生成 curl（脱敏 Authorization/Cookie）", true),
        new("h2", "http", "HTTP/2 帧解析", "输入 HTTP/2 帧 Hex 解析长度/类型/标志/流 ID", true),
        new("wsframe", "ws", "WS 帧解析", "输入 WS 帧头或整帧 Hex 解析 FIN/opcode/MASK/长度", true),
        new("wsmask", "ws", "掩码还原", "输入 4 B 掩码 + 载荷 Hex 还原明文", true),
        new("jsonrpc", "rpc", "JSON-RPC 校验", "输入 JSON-RPC 报文校验 method/id/params 或 error", true),

        // —— 分析类（本地纯计算，不上传、不联网） ——
        new("doh", "dns", "DoH 请求构造", "输入域名 [类型]（如 example.com AAAA），生成 RFC 8484 查询报文与 URL（不联网）", true),
        new("seq", "tcpudp", "序列号分析", "输入 seq len expect [window]（空格分隔），判断重传/乱序/重叠", true),
        new("stream", "tcpudp", "流重组视图", "每行一个分段「序号 Hex」（如 100 48656c6c6f），排序重组并标出缺口/重传", true),
        new("cid", "quic", "连接 ID 解析", "输入 CID Hex、DCID SCID 或 QUIC 长包头报文 Hex", true),
        new("pb", "rpc", "Protobuf 裸解码", "输入 Protobuf 报文 Hex，按 varint/定长/长度分隔解析字段", true),
        new("grpc", "rpc", "gRPC 帧解析", "输入 gRPC 帧 Hex（1 B 压缩标志 + 4 B 长度 + 载荷），支持多帧", true),
        new("script", "custom", "脚本解码草稿", "粘贴字段偏移表（每行：偏移 长度 类型 [名称]），生成只读解码草稿", true),
    ];

    /// <summary>全部工具声明（顺序即界面展示顺序）。</summary>
    public static IReadOnlyList<ProtocolToolDefinition> All => Definitions;

    /// <summary>按标识查声明；未声明的标识返回 <c>null</c>。</summary>
    public static ProtocolToolDefinition? Find(string id) =>
        string.IsNullOrWhiteSpace(id) ? null : Definitions.FirstOrDefault(d => d.Id == id.Trim());
}

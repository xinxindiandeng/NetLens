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

        // —— 规划中：仅在清单中占位，界面灰显，调用返回明确原因 ——
        new("oui", "link", "MAC OUI 厂商", "输入 MAC 前缀（如 A4:B1:C1）查询厂商", false),
        new("vlan", "link", "VLAN 标签解析", "输入 802.1Q TCI，拆 PCP/DEI/VID", false),
        new("ethertype", "link", "EtherType 查询", "输入 0x0800 / 0x86DD 查协议名", false),
        new("subnet", "ip", "子网计算", "输入 IP/掩码（如 192.168.1.24/24）", false),
        new("icmp", "ip", "ICMP 类型码", "输入 type/code（如 3/3）查含义", false),
        new("frag", "ip", "分片偏移换算", "输入 offset 字段值换算字节偏移", false),
        new("seq", "tcpudp", "序列号分析", "输入相对序号与窗口判断重传/乱序", false),
        new("rtt", "tcpudp", "RTT 估算", "输入握手与 ACK 时间估算 RTT", false),
        new("stream", "tcpudp", "流重组视图", "按 5 元组重组当前流（只读）", false),
        new("dnstype", "dns", "记录类型解码", "输入类型值（1 A / 28 AAAA / 65 HTTPS）", false),
        new("doh", "dns", "DoH 请求构造", "生成 RFC 8484 示例（不发起请求）", false),
        new("dnsflag", "dns", "标志位解析", "输入 flags（如 0x8180）拆位", false),
        new("cert", "tls", "证书解析", "输入证书 Base64/PEM 解析主题与有效期", false),
        new("sni", "tls", "SNI 提取", "输入 ClientHello Hex 提取 SNI/ALPN", false),
        new("keylog", "tls", "密钥日志校验", "粘贴 SSLKEYLOGFILE 行校验格式", false),
        new("jwt", "http", "JWT 解码", "输入 token 解出 header/payload（不校验签名）", false),
        new("cookie", "http", "Cookie 解析", "输入 Cookie 头拆键值与属性", false),
        new("curl", "http", "生成 curl", "把当前包转为 curl 命令（脱敏 Authorization）", false),
        new("h2", "http", "HTTP/2 帧解析", "输入帧头 Hex 解析类型/标志/流 ID", false),
        new("wsframe", "ws", "WS 帧解析", "输入帧头 Hex 解析 FIN/opcode/MASK/长度", false),
        new("wsmask", "ws", "掩码还原", "输入掩码与载荷 Hex 还原明文", false),
        new("quicver", "quic", "QUIC 版本", "输入版本号查草案/标准", false),
        new("cid", "quic", "连接 ID 解析", "输入 CID Hex 拆长度与方向", false),
        new("pb", "rpc", "Protobuf 裸解码", "输入 message Hex 按 varint/length 解码", false),
        new("grpc", "rpc", "gRPC 帧解析", "输入 5 字节前缀 + 载荷 Hex", false),
        new("jsonrpc", "rpc", "JSON-RPC 校验", "输入报文校验 method/id/params 结构", false),
        new("script", "custom", "脚本解码草稿", "粘贴字段偏移表生成只读解码草稿", false),
    ];

    /// <summary>全部工具声明（顺序即界面展示顺序）。</summary>
    public static IReadOnlyList<ProtocolToolDefinition> All => Definitions;

    /// <summary>按标识查声明；未声明的标识返回 <c>null</c>。</summary>
    public static ProtocolToolDefinition? Find(string id) =>
        string.IsNullOrWhiteSpace(id) ? null : Definitions.FirstOrDefault(d => d.Id == id.Trim());
}

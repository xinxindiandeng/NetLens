namespace NetLens.Modules.Classification;

/// <summary>内置流量类别标识（稳定 ASCII 标识，供分类器、过滤与展示共用）。</summary>
public static class ClassificationCategories
{
    /// <summary>Web / HTTP 类。</summary>
    public const string Web = "web";

    /// <summary>DNS 域名解析。</summary>
    public const string Dns = "dns";

    /// <summary>网络控制（ARP/ICMP）。</summary>
    public const string NetworkControl = "network-control";

    /// <summary>未识别应用协议的传输层流量。</summary>
    public const string Transport = "transport";

    /// <summary>未知类别。</summary>
    public const string Unknown = "unknown";
}

/// <summary>内置风险标签常量。</summary>
public static class RiskTags
{
    /// <summary>明文凭据（Authorization 头、口令字段等）。</summary>
    public const string CleartextCredentials = "cleartext-credentials";

    /// <summary>私钥材料外泄。</summary>
    public const string PrivateKeyMaterial = "private-key-material";

    /// <summary>传统明文协议（FTP/Telnet/SMTP/POP3/IMAP）。</summary>
    public const string LegacyPlaintext = "legacy-plaintext";
}

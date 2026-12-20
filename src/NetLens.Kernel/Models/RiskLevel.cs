namespace NetLens.Kernel.Models;

/// <summary>风险等级（按严重度递增）。</summary>
public enum RiskLevel
{
    /// <summary>无风险。</summary>
    None,

    /// <summary>低风险（如传统明文协议）。</summary>
    Low,

    /// <summary>中风险（如 Telnet/FTP 明文口令通道）。</summary>
    Medium,

    /// <summary>高风险（如检测到明文凭据或私钥材料）。</summary>
    High,

    /// <summary>严重风险。</summary>
    Critical,
}

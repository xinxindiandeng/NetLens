namespace NetLens.Kernel.Models;

/// <summary>解密密钥来源（审计可见；主文档 §3.6.4）。</summary>
public enum WebRtcKeySource
{
    /// <summary>无密钥。</summary>
    None,

    /// <summary>NSS Key Log 文件。</summary>
    NssKeyLog,

    /// <summary>手工导入。</summary>
    ManualImported,

    /// <summary>实验性 SDP-MITM 扩展点。</summary>
    SdpMitmExperimental,
}

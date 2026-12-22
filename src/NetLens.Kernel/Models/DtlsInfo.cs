namespace NetLens.Kernel.Models;

/// <summary>DTLS 会话信息（握手可见，不保存密钥；主文档 §3.6.4）。</summary>
/// <param name="Version">DTLS 版本。</param>
/// <param name="CipherSuite">密码套件。</param>
/// <param name="LocalFingerprintSha256">本地指纹（SHA-256，可空）。</param>
/// <param name="RemoteFingerprintSha256">对端指纹（SHA-256，可空）。</param>
/// <param name="IsSrtp">是否协商了 SRTP。</param>
/// <param name="IsDecrypted">是否已解密。</param>
public sealed record DtlsInfo(
    string Version,
    string CipherSuite,
    string? LocalFingerprintSha256 = null,
    string? RemoteFingerprintSha256 = null,
    bool IsSrtp = false,
    bool IsDecrypted = false);

namespace NetLens.Kernel.Models;

/// <summary>派生后的会话密钥（模块内部结构，经契约只暴露给解密器；主文档 §3.6.4）。</summary>
/// <param name="ClientWriteKey">客户端写密钥。</param>
/// <param name="ServerWriteKey">服务端写密钥。</param>
/// <param name="ClientSalt">客户端盐。</param>
/// <param name="ServerSalt">服务端盐。</param>
/// <param name="Profile">保护套件名。</param>
/// <param name="Ssrc">SSRC。</param>
public sealed record SrtpSessionKeys(
    byte[] ClientWriteKey,
    byte[] ServerWriteKey,
    byte[] ClientSalt,
    byte[] ServerSalt,
    string Profile,
    uint Ssrc);

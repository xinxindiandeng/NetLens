namespace NetLens.Kernel.Models;

using System.Globalization;

/// <summary>SRTP 主密钥材料（仅内存；不落日志/不落库；主文档 §3.6.4）。</summary>
/// <param name="Ssrc">关联 SSRC（可空表示全局）。</param>
/// <param name="MasterKeyBase64">主密钥（Base64，可空）。</param>
/// <param name="MasterSaltBase64">主盐（Base64，可空）。</param>
/// <param name="ProtectionProfile">保护套件名（可空）。</param>
/// <param name="ClientRandomHex">客户端随机数（十六进制，可空）。</param>
/// <param name="Source">来源。</param>
/// <param name="LoadedAt">加载时间。</param>
public sealed record SrtpKeyMaterial(
    uint? Ssrc,
    string? MasterKeyBase64,
    string? MasterSaltBase64,
    string? ProtectionProfile,
    string? ClientRandomHex,
    WebRtcKeySource Source,
    DateTimeOffset LoadedAt)
{
    /// <summary>生成脱敏描述（只输出来源/长度等元数据，绝不输出密钥内容）。</summary>
    public string ToRedactedString() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"SrtpKeyMaterial(Source={Source}, Ssrc={(Ssrc.HasValue ? Ssrc.Value.ToString(CultureInfo.InvariantCulture) : "*")}, KeyLen={MasterKeyBase64?.Length ?? 0}, SaltLen={MasterSaltBase64?.Length ?? 0}, Profile={ProtectionProfile ?? "-"})");
}

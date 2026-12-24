namespace NetLens.Modules.WeChat;

using NetLens.Kernel.WeChat;

/// <summary>内置格式画像：明文 <c>wxapkg</c> 与 PC 微信 <c>V1MMWX</c>（<c>v1mmwx-v1</c>，社区多工具交叉验证）。</summary>
public static class WxapkgFormatProfiles
{
    /// <summary>明文包画像（只做结构校验，不解密）。</summary>
    public static WxapkgFormatProfile Plain { get; } = new("plain-wxapkg-v1", WxapkgFormatKind.PlainWxapkg, Magic: "0xBE", Verified: true);

    /// <summary><c>V1MMWX</c> 默认画像：PBKDF2-HMAC-SHA1(appid, "saltiest", 1000, 32) + AES-128-CBC + 尾部 XOR。</summary>
    public static WxapkgFormatProfile V1Mmwx { get; } = new(
        "v1mmwx-v1",
        WxapkgFormatKind.V1Mmwx,
        Magic: "V1MMWX",
        HeaderBytes: 14,
        Kdf: "PBKDF2-HMAC-SHA1",
        Salt: "saltiest",
        Iterations: 1000,
        KeyBytes: 32,
        Iv: "the iv: 16 bytes",
        AesBytes: 1024,
        XorKeyChar: 'f',
        Verified: true);

    /// <summary>按标识取画像（未知标识返回 <c>null</c>，不静默降级）。</summary>
    /// <param name="profileId">画像标识。</param>
    public static WxapkgFormatProfile? Find(string profileId) => profileId switch
    {
        "plain-wxapkg-v1" => Plain,
        "v1mmwx-v1" => V1Mmwx,
        _ => null,
    };
}

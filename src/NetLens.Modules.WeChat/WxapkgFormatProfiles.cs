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

    /// <summary>
    /// 校验画像参数（F331：格式参数改为可配置后必须校验，否则按错参数解密只会得到「格式不支持」的误导结论）。
    /// 返回中文错误列表，空列表表示可用。
    /// </summary>
    /// <param name="profile">待校验画像。</param>
    public static IReadOnlyList<string> Validate(WxapkgFormatProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(profile.ProfileId))
        {
            errors.Add("画像标识不能为空");
        }

        if (profile.HeaderBytes <= 0)
        {
            errors.Add("文件头长度必须为正数");
        }

        if (profile.Kind is not (WxapkgFormatKind.PlainWxapkg or WxapkgFormatKind.V1Mmwx))
        {
            errors.Add("画像只适用于明文 wxapkg 与 V1MMWX");
        }

        if (profile.Kind == WxapkgFormatKind.V1Mmwx)
        {
            if (string.IsNullOrEmpty(profile.Salt))
            {
                errors.Add("PBKDF2 盐不能为空");
            }

            if (profile.Iterations <= 0)
            {
                errors.Add("PBKDF2 迭代次数必须为正数");
            }

            if (profile.KeyBytes < 16)
            {
                errors.Add("PBKDF2 输出至少 16 字节（AES-128 取前 16 字节）");
            }

            if (profile.Iv is not { Length: 16 })
            {
                errors.Add("AES-CBC 的 IV 必须是 16 个 ASCII 字符");
            }

            if (profile.AesBytes <= 0 || profile.AesBytes % 16 != 0)
            {
                errors.Add("AES 头部长必须是 16 的正整数倍");
            }

            if (profile.XorKeyChar is null)
            {
                errors.Add("XOR 备用键字符不能为空");
            }
        }

        return errors;
    }
}

namespace NetLens.Modules.WeChat;

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using NetLens.Kernel.WeChat;

/// <summary>
/// <c>V1MMWX</c> 解密：PBKDF2-HMAC-SHA1 派生 AES-128 密钥，前 <see cref="WxapkgFormatProfile.AesBytes"/> 字节 AES-CBC 解密，
/// 其余字节按 appid 倒数第 2 个字符 XOR；解密后必须通过 <c>wxapkg</c> 结构校验，否则 <c>WX-3002</c>（不暴力枚举）。
/// </summary>
public static partial class V1MmwxDecryptor
{
    private const string Magic = "V1MMWX";
    private const int MagicLength = 6;

    /// <summary>appid 形态（从目录名推断时只接受该形态）。</summary>
    /// <param name="appId">候选 appid。</param>
    public static bool LooksLikeAppId(string? appId) => appId is not null && AppIdPattern().IsMatch(appId);

    /// <summary>解密 <c>V1MMWX</c> 包为明文 <c>wxapkg</c> 字节。</summary>
    /// <param name="encrypted">加密文件全部字节（含 6 字节魔数）。</param>
    /// <param name="appId">小程序 appid（同时作为 KDF 密码）。</param>
    /// <param name="profile">画像（缺省 <see cref="WxapkgFormatProfiles.V1Mmwx"/>）。</param>
    public static byte[] Decrypt(ReadOnlySpan<byte> encrypted, string? appId, WxapkgFormatProfile? profile = null)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            throw new WxapkgException("WX-3002", "解密需要小程序 appid（可手动填写）。");
        }

        profile = profile ?? WxapkgFormatProfiles.V1Mmwx;
        var body = encrypted[MagicLength..];
        var iv = Encoding.ASCII.GetBytes(profile.Iv ?? "the iv: 16 bytes");
        var headerLength = Math.Min(profile.AesBytes, body.Length);
        if (headerLength == 0)
        {
            throw new WxapkgException("WX-3002", "加密包为空或头部不足。");
        }

        var keyMaterial = Rfc2898DeriveBytes.Pbkdf2(
            appId,
            Encoding.ASCII.GetBytes(profile.Salt ?? "saltiest"),
            profile.Iterations <= 0 ? 1000 : profile.Iterations,
            HashAlgorithmName.SHA1,
            profile.KeyBytes <= 0 ? 32 : profile.KeyBytes);
        var key = keyMaterial.AsSpan(0, 16).ToArray();

        // 头部按 16 字节对齐解密，末字节是填充长度（1..16）；边界不对直接判画像不符。
        var aligned = headerLength - (headerLength % 16);
        if (aligned <= 0)
        {
            throw new WxapkgException("WX-3002", "加密包头部长度不是 AES 块大小的整数倍。");
        }

        byte[] headerPlain;
        using (var aes = Aes.Create())
        {
            aes.Key = key;
            aes.IV = iv;
            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.None;
            headerPlain = aes.DecryptCbc(body[..aligned], iv, PaddingMode.None);
        }

        var padding = headerPlain[^1];
        var headerBytes = padding is >= 1 and <= 16 ? headerPlain.Length - padding : headerPlain.Length;
        var plain = new byte[headerBytes + (body.Length - aligned)];
        headerPlain.AsSpan(0, headerBytes).CopyTo(plain);
        var xorKey = ResolveXorKey(appId, profile);
        for (var i = aligned; i < body.Length; i++)
        {
            plain[headerBytes + i - aligned] = (byte)(body[i] ^ xorKey);
        }

        if (plain.Length < 14 || plain[0] != 0xBE || plain[13] != 0xED)
        {
            throw new WxapkgException("WX-3002", "解密结果不是有效的 wxapkg（appid 不符或格式变体）。");
        }

        return plain;
    }

    /// <summary>把明文 <c>wxapkg</c> 按同一画像加密，仅用于测试夹具与自检。</summary>
    /// <param name="plain">明文包字节。</param>
    /// <param name="appId">appid。</param>
    /// <param name="profile">画像。</param>
    public static byte[] EncryptForTesting(ReadOnlySpan<byte> plain, string appId, WxapkgFormatProfile? profile = null)
    {
        profile = profile ?? WxapkgFormatProfiles.V1Mmwx;
        var keyMaterial = Rfc2898DeriveBytes.Pbkdf2(
            appId,
            Encoding.ASCII.GetBytes(profile.Salt ?? "saltiest"),
            profile.Iterations <= 0 ? 1000 : profile.Iterations,
            HashAlgorithmName.SHA1,
            profile.KeyBytes <= 0 ? 32 : profile.KeyBytes);
        var key = keyMaterial.AsSpan(0, 16).ToArray();
        var iv = Encoding.ASCII.GetBytes(profile.Iv ?? "the iv: 16 bytes");
        if (plain.Length < 1023)
        {
            throw new ArgumentException("明文 wxapkg 太短，无法按画像加密。", nameof(plain));
        }

        var headerPlain = plain[..1023].ToArray().Concat(new byte[] { 0x01 }).ToArray();

        byte[] headerCipher;
        using (var aes = Aes.Create())
        {
            aes.Key = key;
            aes.IV = iv;
            headerCipher = aes.EncryptCbc(headerPlain, iv, PaddingMode.None);
        }

        var xorKey = ResolveXorKey(appId, profile);
        var result = new byte[MagicLength + headerCipher.Length + (plain.Length - 1023)];
        Encoding.ASCII.GetBytes(Magic, result);
        headerCipher.CopyTo(result, MagicLength);
        for (var i = 1023; i < plain.Length; i++)
        {
            result[MagicLength + headerCipher.Length + i - 1023] = (byte)(plain[i] ^ xorKey);
        }

        return result;
    }

    private static byte ResolveXorKey(string appId, WxapkgFormatProfile profile) =>
        appId.Length >= 2 ? (byte)appId[^2] : (byte)(profile.XorKeyChar ?? 'f');

    [GeneratedRegex("^wx[0-9a-f]{16}$", RegexOptions.CultureInvariant)]
    private static partial Regex AppIdPattern();
}

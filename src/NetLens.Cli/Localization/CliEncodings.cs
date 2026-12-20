namespace NetLens.Cli.Localization;

using System.Text;

/// <summary>
/// 控制台输出编码解析：默认 UTF-8（无 BOM），可切换为 GBK / GB18030 等代码页以适配旧版 Windows 终端。
/// 代码页编码器来自共享框架自带的 <see cref="CodePagesEncodingProvider"/>，不引入第三方包。
/// </summary>
public static class CliEncodings
{
    /// <summary>默认编码名。</summary>
    public const string DefaultName = "utf-8";

    private static readonly object Sync = new();
    private static bool _providerRegistered;

    /// <summary>支持列表（帮助与错误提示用）。</summary>
    public static IReadOnlyList<string> SupportedNames { get; } = ["utf-8", "gbk", "gb18030", "utf-16", "auto"];

    /// <summary>
    /// 解析编码名并返回对应 <see cref="Encoding"/>。
    /// <paramref name="name"/> 为空时取 UTF-8；<c>auto</c> 返回 <paramref name="autoFallback"/>（调用方传入宿主终端原本编码，缺省为 UTF-8）。
    /// </summary>
    public static bool TryResolve(string? name, out Encoding encoding, Encoding? autoFallback = null)
    {
        var normalized = string.IsNullOrWhiteSpace(name) ? DefaultName : name.Trim().ToLowerInvariant();
        switch (normalized)
        {
            case "utf-8":
            case "utf8":
                encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                return true;
            case "auto":
                encoding = autoFallback ?? new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                return true;
            case "utf-16":
            case "utf16":
            case "unicode":
                encoding = new UnicodeEncoding(bigEndian: false, byteOrderMark: false);
                return true;
            case "utf-16be":
                encoding = new UnicodeEncoding(bigEndian: true, byteOrderMark: false);
                return true;
            case "ascii":
                encoding = Encoding.ASCII;
                return true;
            case "latin1":
            case "iso-8859-1":
                encoding = Encoding.Latin1;
                return true;
        }

        if (TryGetCodePageEncoding(normalized, out encoding))
        {
            return true;
        }

        encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        return false;
    }

    private static bool TryGetCodePageEncoding(string name, out Encoding encoding)
    {
        EnsureCodePagesRegistered();
        try
        {
            encoding = Encoding.GetEncoding(name);
            return true;
        }
        catch (ArgumentException)
        {
            encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            return false;
        }
        catch (NotSupportedException)
        {
            encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            return false;
        }
    }

    private static void EnsureCodePagesRegistered()
    {
        // 注册一次即可：GBK(936)/GB18030(54936) 等代码页在 .NET Core 起需显式注册提供程序。
        lock (Sync)
        {
            if (_providerRegistered)
            {
                return;
            }

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _providerRegistered = true;
        }
    }
}

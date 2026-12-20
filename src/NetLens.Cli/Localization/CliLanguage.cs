namespace NetLens.Cli.Localization;

using System.Globalization;

/// <summary>
/// 某一语言的文案视图：按键取模板并格式化。
/// 缺键时回退为键本身（便于测试立即暴露遗漏，而不是运行时抛异常中断用户命令）。
/// </summary>
public sealed class CliText
{
    private readonly IReadOnlyDictionary<string, string> _values;

    /// <summary>构造文案视图。</summary>
    public CliText(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        _values = values;
    }

    /// <summary>取原始模板（缺失返回 <c>null</c>）。</summary>
    public string? Find(string key) => _values.TryGetValue(key, out var value) ? value : null;

    /// <summary>取模板；缺失时返回键名本身。</summary>
    public string Get(string key) => Find(key) ?? key;

    /// <summary>取模板并按 <see cref="CultureInfo.InvariantCulture"/> 格式化（保证小数点为 <c>.</c>）。</summary>
    public string Format(string key, params object?[] args)
    {
        var template = Get(key);
        if (args.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.InvariantCulture, template, args);
        }
        catch (FormatException)
        {
            // 资源模板与调用参数个数不一致时保持可读输出，避免影响主流程。
            return template;
        }
    }
}

/// <summary>CLI 支持的语言：键用于校验/显示，<see cref="Text"/> 提供文案，<see cref="Culture"/> 用于日期等格式。</summary>
public sealed class CliLanguage
{
    private static readonly CliLanguage ChineseLanguage = new("zh-Hans", "zh", "简体中文", CultureInfo.GetCultureInfo("zh-CN"), CliStringTable.ZhHans);
    private static readonly CliLanguage EnglishLanguage = new("en", "en", "English", CultureInfo.InvariantCulture, CliStringTable.En);

    private CliLanguage(string code, string alias, string displayName, CultureInfo culture, IReadOnlyDictionary<string, string> strings)
    {
        Code = code;
        Alias = alias;
        DisplayName = displayName;
        Culture = culture;
        Text = new CliText(strings);
    }

    /// <summary>默认语言：简体中文。</summary>
    public static CliLanguage Chinese => ChineseLanguage;

    /// <summary>英文。</summary>
    public static CliLanguage English => EnglishLanguage;

    /// <summary>全部受支持语言。</summary>
    public static IReadOnlyList<CliLanguage> All { get; } = [ChineseLanguage, EnglishLanguage];

    /// <summary>语言标记（BCP-47 风格：<c>zh-Hans</c> / <c>en</c>）。</summary>
    public string Code { get; }

    /// <summary>短别名（<c>zh</c> / <c>en</c>），用于帮助与错误提示。</summary>
    public string Alias { get; }

    /// <summary>语言自称。</summary>
    public string DisplayName { get; }

    /// <summary>对应区域信息。</summary>
    public CultureInfo Culture { get; }

    /// <summary>文案视图。</summary>
    public CliText Text { get; }

    /// <summary>解析语言名：接受 <c>zh</c>、<c>zh-hans</c>、<c>zh-cn</c>、<c>en</c>、<c>en-us</c> 等（忽略大小写）。</summary>
    public static bool TryParse(string? value, out CliLanguage language)
    {
        var normalized = value?.Trim();
        if (!string.IsNullOrEmpty(normalized))
        {
            if (normalized.Equals("zh", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("zh-", StringComparison.OrdinalIgnoreCase))
            {
                language = ChineseLanguage;
                return true;
            }

            if (normalized.Equals("en", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("en-", StringComparison.OrdinalIgnoreCase))
            {
                language = EnglishLanguage;
                return true;
            }
        }

        language = ChineseLanguage;
        return false;
    }

    /// <summary>
    /// 从原始参数中提前判定语言（供解析错误与帮助文案使用）：
    /// 依次识别 <c>--lang value</c>、<c>--lang=value</c>，其次环境变量 <c>NETLENS_LANG</c>，最后默认中文。
    /// 非法值不在这里报错，交由解析成功后的正式校验统一提示。
    /// </summary>
    public static CliLanguage ResolveFromArguments(IReadOnlyList<string> args, string? environmentValue = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        for (var i = 0; i < args.Count; i++)
        {
            var token = args[i];
            string? candidate = null;
            if (string.Equals(token, "--lang", StringComparison.Ordinal))
            {
                candidate = i + 1 < args.Count ? args[i + 1] : null;
            }
            else if (token.StartsWith("--lang=", StringComparison.Ordinal))
            {
                candidate = token["--lang=".Length..];
            }

            if (candidate is not null)
            {
                return TryParse(candidate, out var parsed) ? parsed : ChineseLanguage;
            }
        }

        return TryParse(environmentValue, out var fromEnvironment) ? fromEnvironment : ChineseLanguage;
    }

    /// <summary>格式化为人类可读的语言列表（错误提示用）：<c>zh、en</c>。</summary>
    public static string SupportedList => string.Join("、", All.Select(language => language.Alias));
}

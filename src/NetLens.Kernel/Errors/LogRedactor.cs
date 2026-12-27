namespace NetLens.Kernel.Errors;

using System.Text.RegularExpressions;

/// <summary>
/// 日志脱敏器（§11.2）：对消息文本与属性字典做键值/令牌替换，命中敏感键的值统一替换为 <c>***</c>。
/// 只做文本模式替换、不做语义判断；空输入原样返回。
/// </summary>
public sealed class LogRedactor
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);

    /// <summary>默认敏感键集合（大小写不敏感）。</summary>
    public static IReadOnlySet<string> DefaultSensitiveKeys { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "authorization",
        "proxy-authorization",
        "cookie",
        "set-cookie",
        "x-api-key",
        "api_key",
        "token",
        "password",
        "secret",
        "passwd",
        "passphrase",
        "private_key",
    };

    private readonly Regex _cookiePair;
    private readonly Regex _keyValuePair;
    private readonly Regex _bareCredential;

    /// <summary>构造脱敏器。</summary>
    /// <param name="sensitiveKeys">额外敏感键（与默认集合合并；为 <c>null</c> 时只用默认集合）。</param>
    public LogRedactor(IEnumerable<string>? sensitiveKeys = null)
    {
        var keys = new HashSet<string>(DefaultSensitiveKeys, StringComparer.OrdinalIgnoreCase);
        if (sensitiveKeys is not null)
        {
            foreach (var key in sensitiveKeys)
            {
                if (!string.IsNullOrWhiteSpace(key))
                {
                    keys.Add(key.Trim());
                }
            }
        }

        SensitiveKeys = keys;
        var names = string.Join("|", keys.OrderBy(key => key, StringComparer.OrdinalIgnoreCase).Select(Regex.Escape));

        // Cookie / Set-Cookie 的值通常含分号分隔的多对键值，单独按整段到行尾（或引号内）脱敏。
        _cookiePair = new Regex(
            $@"(?<key>\b(?:cookie|set-cookie)\b)(?<q>[""']?)(?<sep>\s*[:=]\s*)(?<value>""[^""]*""|'[^']*'|[^\r\n]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        _keyValuePair = new Regex(
            $@"(?<key>\b(?:{names})\b)(?<q>[""']?)(?<sep>\s*[:=]\s*)(?<value>""(?:[^""\\]|\\.)*""|'(?:[^'\\]|\\.)*'|(?:Bearer|Basic)\s+[^\s,;&]+|[^\s,;&]+)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
        _bareCredential = new Regex(
            @"(?<scheme>\b(?:Bearer|Basic)\s+)[A-Za-z0-9._~+/=\-]{4,}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexTimeout);
    }

    /// <summary>当前敏感键集合（默认集合 + 构造时追加）。</summary>
    public IReadOnlySet<string> SensitiveKeys { get; }

    /// <summary>脱敏一段消息文本：敏感键值对替换为 <c>key=***</c>，裸 Bearer/Basic 令牌替换为 <c>Bearer ***</c>。</summary>
    /// <param name="message">原始消息文本。</param>
    public string Redact(string message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return message;
        }

        var result = _bareCredential.Replace(message, "${scheme}***");
        result = _cookiePair.Replace(result, static m => RedactPair(m));
        result = _keyValuePair.Replace(result, static m => RedactPair(m));
        return result;
    }

    /// <summary>按属性键脱敏单个值：敏感键返回 <c>***</c>，非敏感字符串值再做一次消息脱敏。</summary>
    /// <param name="key">属性键。</param>
    /// <param name="value">属性值。</param>
    public object? RedactValue(string key, object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (!string.IsNullOrEmpty(key) && SensitiveKeys.Contains(key))
        {
            return "***";
        }

        return value is string text ? Redact(text) : value;
    }

    /// <summary>脱敏属性字典（返回新字典，不修改入参）。</summary>
    /// <param name="props">原始属性字典。</param>
    public IReadOnlyDictionary<string, object?> RedactProps(IReadOnlyDictionary<string, object?>? props)
    {
        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (props is null)
        {
            return result;
        }

        foreach (var pair in props)
        {
            result[pair.Key] = RedactValue(pair.Key, pair.Value);
        }

        return result;
    }

    private static string RedactPair(Match match) =>
        $"{match.Groups["key"].Value}{match.Groups["q"].Value}{match.Groups["sep"].Value}***";
}

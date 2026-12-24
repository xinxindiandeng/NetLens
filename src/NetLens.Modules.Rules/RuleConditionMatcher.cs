namespace NetLens.Modules.Rules;

using System.Text.RegularExpressions;
using NetLens.Kernel.Models;

/// <summary>规则条件匹配器（应用平面：主机通配、方法、路径正则、头/体条件、状态码范围与 And/Or/Not 组合）。</summary>
public static class RuleConditionMatcher
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    /// <summary>判断交换上下文是否满足规则条件；空条件恒为 <c>true</c>。</summary>
    /// <param name="condition">规则条件（可空）。</param>
    /// <param name="context">交换上下文。</param>
    public static bool Matches(RuleCondition? condition, HttpExchangeContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (condition is null)
        {
            return true;
        }

        var request = context.Request;
        if (!MatchHost(condition.HostPattern, request.Host))
        {
            return false;
        }

        if (!MatchMethod(condition.Method, request.Method))
        {
            return false;
        }

        if (!MatchPath(condition.PathRegex, request))
        {
            return false;
        }

        if (!MatchHeaders(condition.RequestHeaders, request.Headers))
        {
            return false;
        }

        if (!MatchRegex(condition.RequestBodyRegex, request.Body.AsText()))
        {
            return false;
        }

        var needsResponse = condition.ResponseHeaders is not null
            || !string.IsNullOrEmpty(condition.ResponseBodyRegex)
            || condition.MinStatus is not null
            || condition.MaxStatus is not null;
        if (needsResponse)
        {
            if (context.Response is not { } response)
            {
                return false;
            }

            if (!MatchHeaders(condition.ResponseHeaders, response.Headers))
            {
                return false;
            }

            if (!MatchRegex(condition.ResponseBodyRegex, response.Body.AsText()))
            {
                return false;
            }

            if (condition.MinStatus is { } min && response.StatusCode < min)
            {
                return false;
            }

            if (condition.MaxStatus is { } max && response.StatusCode > max)
            {
                return false;
            }
        }

        if (condition.And is not null && !Matches(condition.And, context))
        {
            return false;
        }

        if (condition.Or is not null && !Matches(condition.Or, context))
        {
            return false;
        }

        if (condition.Not is not null && Matches(condition.Not, context))
        {
            return false;
        }

        return true;
    }

    private static bool MatchHost(string? pattern, string? host)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        var value = host ?? string.Empty;
        if (WildcardMatch(pattern, value))
        {
            return true;
        }

        var colon = value.LastIndexOf(':');
        if (colon > 0 && value.IndexOf(':', 0, colon) < 0)
        {
            return WildcardMatch(pattern, value[..colon]);
        }

        return false;
    }

    private static bool WildcardMatch(string pattern, string value)
    {
        var regex = "^" + Regex.Escape(pattern).Replace("\\*", ".*", StringComparison.Ordinal).Replace("\\?", ".", StringComparison.Ordinal) + "$";
        return MatchRegex(regex, value, RegexOptions.IgnoreCase);
    }

    private static bool MatchMethod(string? expected, string? actual)
    {
        if (string.IsNullOrEmpty(expected) || expected == "*")
        {
            return true;
        }

        return string.Equals(expected, actual ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchPath(string? pattern, HttpRequestData request)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        var text = request.Path;
        if (!string.IsNullOrEmpty(request.QueryString))
        {
            text += request.QueryString.StartsWith('?') ? request.QueryString : "?" + request.QueryString;
        }

        return MatchRegex(pattern, text);
    }

    private static bool MatchHeaders(IReadOnlyList<HeaderCondition>? conditions, HttpHeaders headers)
    {
        if (conditions is null)
        {
            return true;
        }

        foreach (var condition in conditions)
        {
            if (condition is null || string.IsNullOrWhiteSpace(condition.Name))
            {
                continue;
            }

            var exists = headers.Contains(condition.Name);
            if (!condition.MustExist)
            {
                if (exists)
                {
                    return false;
                }

                continue;
            }

            if (!exists)
            {
                return false;
            }

            if (string.IsNullOrEmpty(condition.ValuePattern))
            {
                continue;
            }

            var value = headers.Get(condition.Name) ?? string.Empty;
            if (condition.IsRegex)
            {
                if (!MatchRegex(condition.ValuePattern, value))
                {
                    return false;
                }
            }
            else if (!string.Equals(value, condition.ValuePattern, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static bool MatchRegex(string? pattern, string text, RegexOptions options = RegexOptions.None)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            return true;
        }

        try
        {
            return Regex.IsMatch(text, pattern, options, RegexTimeout);
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}

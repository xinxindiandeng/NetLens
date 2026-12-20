namespace NetLens.Modules.Filtering;

using System.Net;
using System.Text.RegularExpressions;

/// <summary>字段值与字面量的比较逻辑（数值/布尔/IP/字符串统一处理）。</summary>
internal static class FilterComparer
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>按运算符比较字段值与字面量。</summary>
    public static bool Matches(FieldValue actual, CompareOperator op, FilterValue literal)
    {
        switch (op)
        {
            case CompareOperator.Eq:
                return AreEqual(actual, literal);
            case CompareOperator.Ne:
                return !AreEqual(actual, literal);
            case CompareOperator.Lt:
                return TryNumbers(actual, literal, out var ltLeft, out var ltRight) && ltLeft < ltRight;
            case CompareOperator.Le:
                return TryNumbers(actual, literal, out var leLeft, out var leRight) && leLeft <= leRight;
            case CompareOperator.Gt:
                return TryNumbers(actual, literal, out var gtLeft, out var gtRight) && gtLeft > gtRight;
            case CompareOperator.Ge:
                return TryNumbers(actual, literal, out var geLeft, out var geRight) && geLeft >= geRight;
            case CompareOperator.Contains:
                return actual.Text.Contains(literal.Raw, StringComparison.OrdinalIgnoreCase);
            case CompareOperator.StartsWith:
                return actual.Text.StartsWith(literal.Raw, StringComparison.OrdinalIgnoreCase);
            case CompareOperator.EndsWith:
                return actual.Text.EndsWith(literal.Raw, StringComparison.OrdinalIgnoreCase);
            case CompareOperator.Matches:
                return MatchesRegex(actual.Text, literal.Raw);
            default:
                return false;
        }
    }

    /// <summary>相等判断（数值按数值、布尔按布尔、IP 按地址、其余忽略大小写字符串）。</summary>
    public static bool AreEqual(FieldValue actual, FilterValue literal)
    {
        if (actual.Kind == FieldValueKind.Number && literal.Kind == FilterValueKind.Number)
        {
            return actual.Number.Equals(literal.Number);
        }

        if (actual.Kind == FieldValueKind.Boolean && literal.Kind == FilterValueKind.Boolean)
        {
            return actual.Boolean == literal.Boolean;
        }

        if (actual.Kind == FieldValueKind.IpAddress || literal.Kind == FilterValueKind.IpAddress)
        {
            if (IPAddress.TryParse(actual.Text, out var left) && IPAddress.TryParse(literal.Raw, out var right))
            {
                return left.Equals(right);
            }
        }

        return string.Equals(actual.Text, literal.Raw, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryNumbers(FieldValue actual, FilterValue literal, out double left, out double right)
    {
        right = literal.Number;
        if (actual.Kind == FieldValueKind.Number && literal.Kind == FilterValueKind.Number)
        {
            left = actual.Number;
            return true;
        }

        left = 0;
        return false;
    }

    private static bool MatchesRegex(string text, string pattern)
    {
        try
        {
            return Regex.IsMatch(text, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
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

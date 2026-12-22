namespace NetLens.Kernel.Models;

using System.Globalization;

/// <summary>语义化版本（<c>MAJOR.MINOR.PATCH[-prerelease][+build]</c>；主文档 §3.8.1）。</summary>
/// <param name="Major">主版本号。</param>
/// <param name="Minor">次版本号。</param>
/// <param name="Patch">修订号。</param>
/// <param name="PreRelease">预发布标识（可空）。</param>
/// <param name="BuildMetadata">构建元数据（可空，参与比较时忽略）。</param>
public readonly record struct SemanticVersion(
    int Major,
    int Minor,
    int Patch,
    string? PreRelease = null,
    string? BuildMetadata = null) : IComparable<SemanticVersion>
{
    /// <summary>是否为预发布版本。</summary>
    public bool IsPreRelease => !string.IsNullOrEmpty(PreRelease);

    /// <summary>尝试解析语义化版本（忽略首尾空白）。</summary>
    /// <param name="text">版本文本。</param>
    /// <param name="version">解析结果。</param>
    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var body = text.Trim();
        string? build = null;
        var plus = body.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0)
        {
            build = body[(plus + 1)..];
            body = body[..plus];
            if (!IsValidIdentifiers(build))
            {
                return false;
            }
        }

        string? pre = null;
        var dash = body.IndexOf('-', StringComparison.Ordinal);
        if (dash >= 0)
        {
            pre = body[(dash + 1)..];
            body = body[..dash];
            if (!IsValidIdentifiers(pre))
            {
                return false;
            }
        }

        var parts = body.Split('.');
        if (parts.Length != 3
            || !TryParseNumber(parts[0], out var major)
            || !TryParseNumber(parts[1], out var minor)
            || !TryParseNumber(parts[2], out var patch))
        {
            return false;
        }

        version = new SemanticVersion(major, minor, patch, pre, build);
        return true;
    }

    /// <summary>比较两个版本（预发布低于同号正式版；忽略构建元数据）。</summary>
    /// <param name="other">对端版本。</param>
    public int CompareTo(SemanticVersion other)
    {
        var compare = Major.CompareTo(other.Major);
        if (compare != 0)
        {
            return compare;
        }

        compare = Minor.CompareTo(other.Minor);
        if (compare != 0)
        {
            return compare;
        }

        compare = Patch.CompareTo(other.Patch);
        if (compare != 0)
        {
            return compare;
        }

        var leftEmpty = string.IsNullOrEmpty(PreRelease);
        var rightEmpty = string.IsNullOrEmpty(other.PreRelease);
        if (leftEmpty || rightEmpty)
        {
            return leftEmpty && rightEmpty ? 0 : leftEmpty ? 1 : -1;
        }

        var leftParts = PreRelease!.Split('.');
        var rightParts = other.PreRelease!.Split('.');
        var count = Math.Min(leftParts.Length, rightParts.Length);
        for (var index = 0; index < count; index++)
        {
            compare = CompareIdentifier(leftParts[index], rightParts[index]);
            if (compare != 0)
            {
                return compare;
            }
        }

        return leftParts.Length.CompareTo(rightParts.Length);
    }

    /// <inheritdoc />
    public override string ToString()
    {
        var text = string.Create(CultureInfo.InvariantCulture, $"{Major}.{Minor}.{Patch}");
        if (!string.IsNullOrEmpty(PreRelease))
        {
            text += "-" + PreRelease;
        }

        if (!string.IsNullOrEmpty(BuildMetadata))
        {
            text += "+" + BuildMetadata;
        }

        return text;
    }

    /// <summary>小于运算符。</summary>
    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;

    /// <summary>大于运算符。</summary>
    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;

    /// <summary>小于等于运算符。</summary>
    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    /// <summary>大于等于运算符。</summary>
    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;

    private static bool TryParseNumber(string part, out int value)
    {
        value = 0;
        return part.Length > 0
            && int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidIdentifiers(string text)
    {
        if (text.Length == 0)
        {
            return false;
        }

        foreach (var segment in text.Split('.'))
        {
            if (segment.Length == 0)
            {
                return false;
            }

            foreach (var ch in segment)
            {
                if (!char.IsAsciiLetterOrDigit(ch) && ch != '-')
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static int CompareIdentifier(string left, string right)
    {
        var leftNumeric = IsNumeric(left);
        var rightNumeric = IsNumeric(right);
        if (leftNumeric && rightNumeric)
        {
            var leftTrimmed = left.TrimStart('0');
            var rightTrimmed = right.TrimStart('0');
            var lengthCompare = leftTrimmed.Length.CompareTo(rightTrimmed.Length);
            return lengthCompare != 0 ? lengthCompare : string.CompareOrdinal(leftTrimmed, rightTrimmed);
        }

        if (leftNumeric)
        {
            return -1;
        }

        if (rightNumeric)
        {
            return 1;
        }

        return string.CompareOrdinal(left, right);
    }

    private static bool IsNumeric(string text)
    {
        foreach (var ch in text)
        {
            if (!char.IsAsciiDigit(ch))
            {
                return false;
            }
        }

        return text.Length > 0;
    }
}

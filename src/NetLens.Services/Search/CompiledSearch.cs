namespace NetLens.Services.Search;

using System.Text;
using System.Text.RegularExpressions;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>已校验并预编译的搜索请求（字节模式、十六进制字节或正则只编译一次）。</summary>
internal sealed class CompiledSearch
{
    private const int RegexTimeoutMs = 250;

    private CompiledSearch(SearchRequest request, byte[]? pattern, Regex? regex)
    {
        Request = request;
        Text = request.Text;
        Pattern = pattern;
        Regex = regex;
    }

    /// <summary>原始请求。</summary>
    public SearchRequest Request { get; }

    /// <summary>搜索文本。</summary>
    public string Text { get; }

    /// <summary>字节模式（子串/整词/十六进制）；正则模式为 <c>null</c>。</summary>
    public byte[]? Pattern { get; }

    /// <summary>正则表达式；非正则模式为 <c>null</c>。</summary>
    public Regex? Regex { get; }

    /// <summary>匹配模式。</summary>
    public SearchMode Mode => Request.Mode;

    /// <summary>是否忽略大小写（仅文本/字节模式生效）。</summary>
    public bool IgnoreCase => !Request.CaseSensitive;

    /// <summary>是否整词匹配。</summary>
    public bool WholeWord => Request.Mode == SearchMode.WholeWord;

    /// <summary>校验请求并编译模式；非法输入抛 <see cref="NetLensException"/>（Validation/Internal）。</summary>
    public static CompiledSearch Create(SearchRequest request, bool hasPipeline)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateBasics(request);
        var needsPipeline = request.Mode == SearchMode.ExactField
            || request.PreFilter is not null
            || (request.Scope & SearchScope.Payload) != 0;
        if (needsPipeline && !hasPipeline)
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Internal, "search.no_dissector", "未配置解析管线，无法执行负载/字段搜索。"));
        }

        var text = request.Text ?? string.Empty;
        return request.Mode switch
        {
            SearchMode.HexBytes => CreateHex(request, text),
            SearchMode.Regex => CreateRegex(request, text),
            _ => CreateLiteral(request, text),
        };
    }

    private static void ValidateBasics(SearchRequest request)
    {
        if (request.SessionId <= 0)
        {
            throw Invalid("search.invalid_session", $"会话 ID 非法：{request.SessionId}。");
        }

        if (request.MaxResults <= 0)
        {
            throw Invalid("search.invalid_limit", $"最大命中数必须为正整数：{request.MaxResults}。");
        }

        if (request.Scope == SearchScope.None)
        {
            throw Invalid("search.invalid_scope", "搜索范围不能为空（可选 payload、packet 或 all）。");
        }

        if (request.ContextBytes < 0)
        {
            throw Invalid("search.invalid_context", "片段上下文长度不能为负数。");
        }
    }

    private static CompiledSearch CreateHex(SearchRequest request, string text)
    {
        var span = text.AsSpan().Trim();
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            span = span[2..];
        }

        var bytes = new List<byte>(span.Length / 2);
        var high = -1;
        foreach (var ch in span)
        {
            if (ch is ' ' or '\t' or '\r' or '\n' or ':' or '-' or ',')
            {
                continue;
            }

            var digit = HexValue(ch);
            if (digit < 0)
            {
                throw Invalid("search.invalid_hex", $"十六进制搜索串包含非法字符：{ch}。", "示例：48 65 6c 6c 6f 或 0x48656c6c6f");
            }

            if (high < 0)
            {
                high = digit;
            }
            else
            {
                bytes.Add((byte)((high << 4) | digit));
                high = -1;
            }
        }

        if (high >= 0)
        {
            throw Invalid("search.invalid_hex", "十六进制搜索串长度必须为偶数（每字节两位）。");
        }

        if (bytes.Count == 0)
        {
            throw Invalid("search.empty_query", "搜索内容不能为空。");
        }

        return new CompiledSearch(request, [.. bytes], null);
    }

    private static CompiledSearch CreateRegex(SearchRequest request, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw Invalid("search.empty_query", "搜索内容不能为空。");
        }

        var options = RegexOptions.CultureInvariant | (request.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        try
        {
            var regex = new Regex(text, options, TimeSpan.FromMilliseconds(RegexTimeoutMs));
            return new CompiledSearch(request, null, regex);
        }
        catch (ArgumentException ex)
        {
            throw Invalid("search.invalid_regex", $"正则表达式非法：{ex.Message}");
        }
    }

    private static CompiledSearch CreateLiteral(SearchRequest request, string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            throw Invalid("search.empty_query", "搜索内容不能为空。");
        }

        return new CompiledSearch(request, Encoding.UTF8.GetBytes(text), null);
    }

    private static int HexValue(char ch)
    {
        if (ch is >= '0' and <= '9')
        {
            return ch - '0';
        }

        if (ch is >= 'a' and <= 'f')
        {
            return ch - 'a' + 10;
        }

        if (ch is >= 'A' and <= 'F')
        {
            return ch - 'A' + 10;
        }

        return -1;
    }

    private static NetLensException Invalid(string code, string message, string? hint = null) =>
        new(new ErrorInfo(ErrorKind.Validation, code, message, hint));
}

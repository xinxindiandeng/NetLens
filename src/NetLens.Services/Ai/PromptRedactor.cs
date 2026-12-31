namespace NetLens.Services.Ai;

using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NetLens.Kernel.Contracts;

/// <summary>
/// 提示词脱敏（M13）：把问题文本里的常见敏感信息替换为占位标记，再交给 Provider。
/// 只做文本替换、不做语义判断；上下文引用（流 Id 等）原样保留。
/// </summary>
public static partial class PromptRedactor
{
    /// <summary>脱敏后的文本；空输入返回空串，无敏感信息时原样返回。</summary>
    /// <param name="text">原始文本（可空）。</param>
    public static string Redact(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var value = SecretHeader().Replace(text, "$1<secret>");
        value = BearerToken().Replace(value, "$1<token>");
        value = ApiKeyToken().Replace(value, "<token>");
        value = Email().Replace(value, "<email>");
        value = IdCard().Replace(value, "<id>");
        value = Phone().Replace(value, "<phone>");
        value = UserPath().Replace(value, "$1<user>");
        value = Ipv4().Replace(value, "<ip>");
        // 放在最后：身份证已被替换，剩下的 13–19 位连续数字按卡号处理（会误伤长序号，属已知上限）。
        return BankCard().Replace(value, "<card>");
    }

    [GeneratedRegex(@"^(\s*(?:authorization|proxy-authorization|cookie|set-cookie)\s*:\s*)[^\r\n]+", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex SecretHeader();

    [GeneratedRegex(@"\b(bearer\s+)[A-Za-z0-9._\-+/=]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"\bsk-[A-Za-z0-9_\-]{8,}")]
    private static partial Regex ApiKeyToken();

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<!\d)\d{17}[\dXx](?!\d)")]
    private static partial Regex IdCard();

    [GeneratedRegex(@"(?<!\d)1[3-9]\d{9}(?!\d)")]
    private static partial Regex Phone();

    [GeneratedRegex(@"(?i)([A-Z]:\\Users\\|/home/)[^\\/\s]+")]
    private static partial Regex UserPath();

    [GeneratedRegex(@"(?<!\d)(?:\d{1,3}\.){3}\d{1,3}(?!\d)")]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"(?<!\d)\d{13,19}(?!\d)")]
    private static partial Regex BankCard();
}

/// <summary>
/// 脱敏装饰器（M13）：调用前把问题文本脱敏，回答原样透传；可叠在任意 Provider 外层（含注册表里的实现）。
/// 内层支持流式时按分片透传（<see cref="IStreamingAiEngine"/>），否则退化为一次性分片。
/// </summary>
public sealed class RedactingAiEngine : IStreamingAiEngine
{
    private readonly IAiEngine _inner;

    /// <summary>包装内层引擎。</summary>
    /// <param name="inner">真正执行提问的引擎。</param>
    public RedactingAiEngine(IAiEngine inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        _inner = inner;
    }

    /// <inheritdoc />
    public Task<AiAnswer> AskAsync(AiQuestion question, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        return _inner.AskAsync(RedactQuestion(question), ct);
    }

    /// <inheritdoc />
    public async IAsyncEnumerable<AiAnswerChunk> AskStreamingAsync(AiQuestion question, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(question);
        var redacted = RedactQuestion(question);
        if (_inner is IStreamingAiEngine streaming)
        {
            await foreach (var chunk in streaming.AskStreamingAsync(redacted, ct).ConfigureAwait(false))
            {
                yield return chunk;
            }

            yield break;
        }

        var answer = await _inner.AskAsync(redacted, ct).ConfigureAwait(false);
        yield return new AiAnswerChunk(answer.Text, IsFinal: true, ErrorCode: answer.ErrorCode, Model: answer.Model);
    }

    private static AiQuestion RedactQuestion(AiQuestion question)
    {
        var redacted = PromptRedactor.Redact(question.Prompt);
        return redacted == question.Prompt ? question : question with { Prompt = redacted };
    }
}

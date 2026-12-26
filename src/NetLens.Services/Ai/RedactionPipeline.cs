namespace NetLens.Services.Ai;

/// <summary>
/// 脱敏管线（M13）：把提示词里的凭据头、Token、邮箱、手机号、路径、IP 等替换为占位标记。
/// 只做文本替换，不做语义判断；无敏感信息时原样返回。
/// </summary>
public static class RedactionPipeline
{
    /// <summary>对文本脱敏；空输入返回空串。</summary>
    /// <param name="text">原始文本（可空）。</param>
    public static string Redact(string? text) => PromptRedactor.Redact(text);
}

namespace NetLens.Cli;

using NetLens.Cli.Localization;

/// <summary>
/// 一次命令执行的输出上下文：封装 stdout/stderr 写入器与当前语言，便于命令统一本地化输出并在测试中捕获。
/// </summary>
public sealed class CliContext
{
    /// <summary>构造上下文。</summary>
    public CliContext(TextWriter output, TextWriter error, CliLanguage language)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(language);
        Output = output;
        Error = error;
        Language = language;
    }

    /// <summary>标准输出（命令结果）。</summary>
    public TextWriter Output { get; }

    /// <summary>标准错误（错误、提示与日志）。</summary>
    public TextWriter Error { get; }

    /// <summary>当前语言。</summary>
    public CliLanguage Language { get; }

    /// <summary>取当前语言模板（缺失时返回键名）。</summary>
    public string T(string key) => Language.Text.Get(key);

    /// <summary>取当前语言模板并格式化。</summary>
    public string F(string key, params object?[] args) => Language.Text.Format(key, args);

    /// <summary>切换语言（保留输出写入器）。</summary>
    public CliContext WithLanguage(CliLanguage language) => new(Output, Error, language);
}

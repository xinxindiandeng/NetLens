namespace NetLens.Modules.WeChat;

using System.Text;
using System.Text.Json;
using NetLens.Kernel.WeChat;

/// <summary>
/// 小程序代码解码（F322）：只做文本级格式化，不执行、不反编译、不联网、不改写代码语义。
/// <list type="bullet">
/// <item>JSON / SourceMap：按缩进重排（带注释与尾逗号的宽松输入）。</item>
/// <item>WXML：按标签嵌套缩进。</item>
/// <item>WXSS：按规则块缩进。</item>
/// <item>JS / WXS：原样返回（美化需要 AST 重排，超出「不改语义」的边界）。</item>
/// </list>
/// </summary>
public static class MiniProgramDecoder
{
    /// <summary>输出文本上限（1 M 字符）；超出截断并置 <see cref="MiniProgramDecodedText.Truncated"/>。</summary>
    public const int MaxOutputChars = 1024 * 1024;

    private const int IndentWidth = 2;
    private const string NewLine = "\r\n";

    private static readonly JsonDocumentOptions JsonOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    /// <summary>按文件读取结果解码（二进制直接返回空文本并说明）。</summary>
    /// <param name="content">包内文件内容。</param>
    public static MiniProgramDecodedText Decode(MiniProgramFileContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.IsText)
        {
            return new MiniProgramDecodedText(
                content.RelativePath,
                content.Kind,
                string.Empty,
                Formatted: false,
                content.Truncated,
                "二进制内容不参与解码。");
        }

        return Decode(content.RelativePath, content.Kind, content.Text, content.Truncated);
    }

    /// <summary>按文件类型解码纯文本。</summary>
    /// <param name="relativePath">相对路径（仅回填结果）。</param>
    /// <param name="kind">文件类型。</param>
    /// <param name="text">原文。</param>
    /// <param name="truncated">原文是否已被读取上限截断。</param>
    public static MiniProgramDecodedText Decode(string relativePath, MiniProgramFileKind kind, string text, bool truncated = false)
    {
        ArgumentNullException.ThrowIfNull(relativePath);
        ArgumentNullException.ThrowIfNull(text);
        var (output, formatted, notice) = kind switch
        {
            MiniProgramFileKind.Json or MiniProgramFileKind.SourceMap => BeautifyJson(text),
            MiniProgramFileKind.Wxml => (FormatWxml(text), true, (string?)null),
            MiniProgramFileKind.Wxss => (FormatWxss(text), true, (string?)null),
            MiniProgramFileKind.JavaScript or MiniProgramFileKind.Wxs => (text, false, "JS / WXS 原样返回：美化需 AST 重排，本实现不改写代码语义。"),
            _ => (text, false, (string?)null),
        };

        if (output.Length > MaxOutputChars)
        {
            output = output[..MaxOutputChars];
            truncated = true;
        }

        return new MiniProgramDecodedText(relativePath, kind, output, formatted, truncated, notice);
    }

    private static (string Text, bool Formatted, string? Notice) BeautifyJson(string text)
    {
        try
        {
            // 用 JsonDocument 再序列化可以保序、保住原始数字文本，且不引入自己的解析器。
            using var document = JsonDocument.Parse(text, JsonOptions);
            return (JsonSerializer.Serialize(document.RootElement, IndentedJson), true, null);
        }
        catch (JsonException)
        {
            // ponytail: 小程序 json 常带注释或非严格语法，已放宽仍失败就原样返回并说明，不做容错解析。
            return (text, false, "JSON 解析失败，保留原文。");
        }
    }

    private static string FormatWxml(string text) => Indent(
        SplitWxml(text),
        opens: line => line.StartsWith('<')
            && !line.StartsWith("</", StringComparison.Ordinal)
            && !line.StartsWith("<!", StringComparison.Ordinal)
            && !line.EndsWith("/>", StringComparison.Ordinal),
        closes: line => line.StartsWith("</", StringComparison.Ordinal));

    private static string FormatWxss(string text)
    {
        var normalized = text
            .Replace("{", "{" + NewLine, StringComparison.Ordinal)
            .Replace("}", NewLine + "}" + NewLine, StringComparison.Ordinal)
            .Replace(";", ";" + NewLine, StringComparison.Ordinal);
        return Indent(
            normalized.Split('\n'),
            opens: line => line.EndsWith('{'),
            closes: line => line.StartsWith('}'));
    }

    /// <summary>逐行去空白并按块缩进（先减层再输出，保证闭合行与开启行同级）。</summary>
    private static string Indent(IEnumerable<string> lines, Func<string, bool> opens, Func<string, bool> closes)
    {
        var builder = new StringBuilder();
        var depth = 0;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0)
            {
                continue;
            }

            if (closes(line) && depth > 0)
            {
                depth--;
            }

            builder.Append(' ', depth * IndentWidth).Append(line).Append(NewLine);
            if (opens(line))
            {
                depth++;
            }
        }

        return builder.ToString().TrimEnd('\r', '\n');
    }

    /// <summary>把 WXML 切成「标签 / 文本」节点；<c>{{ }}</c> 绑定内的 <c>&lt;</c> 是运算符，不参与切分。</summary>
    private static List<string> SplitWxml(string text)
    {
        var nodes = new List<string>();
        var buffer = new StringBuilder();
        var bindingDepth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var current = text[index];
            if (current == '{' && index + 1 < text.Length && text[index + 1] == '{')
            {
                bindingDepth++;
                buffer.Append("{{");
                index++;
                continue;
            }

            if (current == '}' && index + 1 < text.Length && text[index + 1] == '}' && bindingDepth > 0)
            {
                bindingDepth--;
                buffer.Append("}}");
                index++;
                continue;
            }

            if (current == '<' && bindingDepth == 0)
            {
                FlushText(buffer, nodes);
                var end = text.IndexOf('>', index);
                if (end < 0)
                {
                    nodes.Add(text[index..]);
                    return nodes;
                }

                nodes.Add(text[index..(end + 1)]);
                index = end;
                continue;
            }

            buffer.Append(current);
        }

        FlushText(buffer, nodes);
        return nodes;
    }

    private static void FlushText(StringBuilder buffer, List<string> nodes)
    {
        var value = buffer.ToString().Trim();
        buffer.Clear();
        if (value.Length > 0)
        {
            nodes.Add(value);
        }
    }
}

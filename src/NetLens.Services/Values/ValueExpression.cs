namespace NetLens.Services.Values;

using System.Globalization;
using System.Text;

/// <summary>
/// 取值器表达式（UI 规范 §26.4.8「添加表达式」）：只有白名单函数 + <c>{引用}</c>，没有运算符与变量。
/// ponytail: 手写单趟递归下降解析，够用即止；已知上限 = 不支持算术 / 不支持括号表达式 / 字符串无转义，
/// 需要时再换真正的表达式引擎（白名单与 <see cref="Evaluate"/> 签名可保持不变）。
/// </summary>
public static class ValueExpression
{
    /// <summary>白名单函数（顺序即报错提示顺序）。</summary>
    public static readonly string[] Functions =
    [
        "lower", "upper", "trim", "len", "hex", "num", "sub", "replace", "concat",
    ];

    private const int MaxDepth = 32;

    /// <summary>求值一条表达式；语法 / 函数 / 参数错误抛中文 <see cref="FormatException"/>。</summary>
    /// <param name="expression">表达式文本，如 <c>upper(sub({载荷},0,4))</c>。</param>
    /// <param name="resolve">解析 <c>{引用}</c>（返回被引用值的取值结果）。</param>
    public static string Evaluate(string? expression, Func<string, string> resolve)
    {
        ArgumentNullException.ThrowIfNull(resolve);
        if (string.IsNullOrWhiteSpace(expression))
        {
            throw new FormatException("表达式为空。");
        }

        var parser = new Parser(expression, resolve);
        var value = parser.ReadValue(0);
        if (!parser.End)
        {
            throw new FormatException($"表达式第 {parser.Position + 1} 个字符处有多余内容（只支持单个函数调用）。");
        }

        return value;
    }

    private sealed class Parser(string text, Func<string, string> resolve)
    {
        private readonly string _text = text;
        private readonly Func<string, string> _resolve = resolve;
        private int _index;

        public int Position => _index;

        public bool End
        {
            get
            {
                Skip();
                return _index >= _text.Length;
            }
        }

        public string ReadValue(int depth)
        {
            if (depth > MaxDepth)
            {
                throw new FormatException($"表达式嵌套过深（上限 {MaxDepth} 层）。");
            }

            Skip();
            if (_index >= _text.Length)
            {
                throw new FormatException("表达式不完整：缺少函数、引用或字面量。");
            }

            var c = _text[_index];
            if (c == '{')
            {
                return ReadReference();
            }

            if (c is '"' or '\'')
            {
                return ReadString();
            }

            if (char.IsDigit(c) || c == '-' || c == '+')
            {
                return ReadNumber();
            }

            if (char.IsLetter(c))
            {
                return ReadCall(depth);
            }

            throw new FormatException($"第 {_index + 1} 个字符「{c}」不是函数、引用或字面量。");
        }

        private string ReadCall(int depth)
        {
            var start = _index;
            while (_index < _text.Length && (char.IsLetterOrDigit(_text[_index]) || _text[_index] == '_'))
            {
                _index++;
            }

            var name = _text[start.._index].ToLowerInvariant();
            Skip();
            if (_index >= _text.Length || _text[_index] != '(')
            {
                throw new FormatException($"函数「{name}」后面缺少「(」。");
            }

            _index++;
            var args = new List<string>();
            Skip();
            if (_index < _text.Length && _text[_index] == ')')
            {
                _index++;
            }
            else
            {
                while (true)
                {
                    args.Add(ReadValue(depth + 1));
                    Skip();
                    if (_index >= _text.Length)
                    {
                        throw new FormatException($"函数「{name}」缺少右括号「)」。");
                    }

                    if (_text[_index] == ',')
                    {
                        _index++;
                        continue;
                    }

                    if (_text[_index] == ')')
                    {
                        _index++;
                        break;
                    }

                    throw new FormatException($"函数「{name}」的参数之间缺少逗号（第 {_index + 1} 个字符）。");
                }
            }

            return Invoke(name, args);
        }

        private static string Invoke(string name, List<string> args) => name switch
        {
            "lower" => One(name, args).ToLowerInvariant(),
            "upper" => One(name, args).ToUpperInvariant(),
            "trim" => One(name, args).Trim(),
            "len" => One(name, args).Length.ToString(CultureInfo.InvariantCulture),
            "hex" => Convert.ToHexString(Encoding.UTF8.GetBytes(One(name, args))),
            "num" => Number(One(name, args)),
            "sub" => Sub(args),
            "replace" => Replace(args),
            "concat" => string.Concat(args),
            _ => throw new FormatException($"未知函数「{name}」（白名单：{string.Join(" / ", Functions)}）。"),
        };

        private static string One(string name, List<string> args) => args.Count == 1
            ? args[0]
            : throw new FormatException($"函数「{name}」需要 1 个参数（当前 {args.Count} 个）。");

        private static string Number(string hex)
        {
            try
            {
                return Encoding.UTF8.GetString(Convert.FromHexString(hex));
            }
            catch (FormatException)
            {
                throw new FormatException($"函数「num」的参数不是合法 Hex：「{hex}」。");
            }
        }

        private static string Sub(List<string> args)
        {
            if (args.Count != 3)
            {
                throw new FormatException($"函数「sub」需要 3 个参数（当前 {args.Count} 个）。");
            }

            if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var start) || start < 0)
            {
                throw new FormatException($"函数「sub」的起始位置必须是 ≥ 0 的整数（当前「{args[1]}」）。");
            }

            if (!int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) || length < 0)
            {
                throw new FormatException($"函数「sub」的长度必须是 ≥ 0 的整数（当前「{args[2]}」）。");
            }

            return start >= args[0].Length ? string.Empty : args[0].Substring(start, Math.Min(length, args[0].Length - start));
        }

        private static string Replace(List<string> args)
        {
            if (args.Count != 3)
            {
                throw new FormatException($"函数「replace」需要 3 个参数（当前 {args.Count} 个）。");
            }

            if (args[1].Length == 0)
            {
                throw new FormatException("函数「replace」的被替换文本不能为空。");
            }

            return args[0].Replace(args[1], args[2], StringComparison.Ordinal);
        }

        private string ReadReference()
        {
            _index++;
            var start = _index;
            while (_index < _text.Length && _text[_index] != '}')
            {
                _index++;
            }

            if (_index >= _text.Length)
            {
                throw new FormatException("引用缺少右花括号「}」。");
            }

            var name = _text[start.._index].Trim();
            _index++;
            if (name.Length == 0)
            {
                throw new FormatException("引用「{}」里缺少值名称。");
            }

            return _resolve(name);
        }

        private string ReadString()
        {
            var quote = _text[_index];
            _index++;
            var start = _index;
            while (_index < _text.Length && _text[_index] != quote)
            {
                _index++;
            }

            if (_index >= _text.Length)
            {
                throw new FormatException($"字符串字面量缺少结束引号「{quote}」。");
            }

            var value = _text[start.._index];
            _index++;
            return value;
        }

        private string ReadNumber()
        {
            var start = _index;
            if (_text[_index] is '-' or '+')
            {
                _index++;
            }

            while (_index < _text.Length && char.IsDigit(_text[_index]))
            {
                _index++;
            }

            var value = _text[start.._index];
            if (!long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                throw new FormatException($"「{value}」不是合法整数。");
            }

            return value;
        }

        private void Skip()
        {
            while (_index < _text.Length && char.IsWhiteSpace(_text[_index]))
            {
                _index++;
            }
        }
    }
}

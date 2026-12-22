namespace NetLens.Services.Values;

using System.Globalization;
using System.Text.Json.Serialization;
using NetLens.Services.Toolbox;

/// <summary>取值器的一行值定义（UI 规范 §26.4.8：从封包取值 / 添加简单值 / 添加表达式）。</summary>
/// <param name="Name">值名称（值集内唯一，<c>{引用}</c> 按它解析）。</param>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "source")]
[JsonDerivedType(typeof(PacketValueItem), "packet")]
[JsonDerivedType(typeof(LiteralValueItem), "literal")]
[JsonDerivedType(typeof(ExpressionValueItem), "expression")]
public abstract record ValueItem(string Name);

/// <summary>从封包取值：偏移 + 长度 + 类型（越界由 <see cref="PacketValueReader"/> 给可用范围）。</summary>
public sealed record PacketValueItem(string Name, int Offset, int Length, PacketValueKind Kind) : ValueItem(Name);

/// <summary>简单值：不依赖封包，内容按类型解析（解析失败给出中文原因）。</summary>
public sealed record LiteralValueItem(string Name, PacketValueKind Kind, string Content) : ValueItem(Name);

/// <summary>表达式：白名单函数 + <c>{引用}</c>，结果恒为文本；保存时检测循环引用。</summary>
public sealed record ExpressionValueItem(string Name, string Expression) : ValueItem(Name);

/// <summary>
/// 值集求值（UI 规范 §26.4.8）：一行一值，表达式可用 <c>{名称}</c> 引用其它行；
/// 循环引用只让该行标错（中文原因含引用路径），不影响其它值；引用次数超过
/// <see cref="MaxSteps"/> 直接中止，避免病态表达式拖死界面。
/// </summary>
public sealed class ValueSetEvaluator
{
    /// <summary>表达式步数上限（规范 §26.4.8：10k）。</summary>
    public const int MaxSteps = 10_000;

    private readonly Dictionary<string, ValueItem> _items;
    private readonly byte[] _packet;
    private readonly Dictionary<string, PacketValueRead> _cache = new(StringComparer.Ordinal);
    private readonly List<string> _stack = [];
    private int _steps;

    /// <summary>构造值集求值器。</summary>
    /// <param name="items">值定义（名称需唯一，重名后者生效）。</param>
    /// <param name="packet">封包字节（无封包传 <c>null</c>；仅封包行会用到）。</param>
    public ValueSetEvaluator(IReadOnlyList<ValueItem> items, byte[]? packet = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        _items = new Dictionary<string, ValueItem>(items.Count, StringComparer.Ordinal);
        foreach (var item in items)
        {
            _items[item.Name] = item;
        }

        _packet = packet ?? [];
    }

    /// <summary>求值一个值（递归求值其引用；失败抛中文 <see cref="FormatException"/>）。</summary>
    /// <param name="name">值名称。</param>
    public PacketValueRead Evaluate(string name)
    {
        if (_cache.TryGetValue(name, out var cached))
        {
            return cached;
        }

        if (!_items.TryGetValue(name, out var item))
        {
            throw new FormatException($"未定义的值「{name}」。");
        }

        if (_stack.Contains(name, StringComparer.Ordinal))
        {
            throw new FormatException($"循环引用：{string.Join(" → ", _stack)} → {name}。");
        }

        Charge();
        _stack.Add(name);
        try
        {
            var read = item switch
            {
                PacketValueItem packet => PacketValueReader.Read(_packet, packet.Offset, packet.Length, packet.Kind),
                LiteralValueItem literal => Literal(literal),
                ExpressionValueItem expression => Expression(expression),
                _ => throw new FormatException($"不支持的值定义：{item.GetType().Name}。"),
            };
            _cache[name] = read;
            return read;
        }
        finally
        {
            _stack.RemoveAt(_stack.Count - 1);
        }
    }

    private string Resolve(string name)
    {
        Charge();
        return Evaluate(name).CopyText;
    }

    private void Charge()
    {
        if (++_steps > MaxSteps)
        {
            throw new FormatException($"表达式步数超过上限 {MaxSteps.ToString(CultureInfo.InvariantCulture)}，已中止。");
        }
    }

    private static PacketValueRead Literal(LiteralValueItem item) => item.Kind switch
    {
        PacketValueKind.Integer => Integer(item),
        PacketValueKind.Float => Float(item),
        PacketValueKind.ByteArray => Hex(item),
        _ => new PacketValueRead(0, 0, item.Content, item.Content),
    };

    private static PacketValueRead Integer(LiteralValueItem item)
    {
        if (!long.TryParse(item.Content.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"简单值「{item.Name}」的内容「{item.Content}」不能按整数解析。");
        }

        var text = value.ToString(CultureInfo.InvariantCulture);
        return new PacketValueRead(0, 0, $"{text} (0x{value:X})", text);
    }

    private static PacketValueRead Float(LiteralValueItem item)
    {
        if (!double.TryParse(item.Content.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            throw new FormatException($"简单值「{item.Name}」的内容「{item.Content}」不能按浮点解析。");
        }

        var text = value.ToString("R", CultureInfo.InvariantCulture);
        return new PacketValueRead(0, 0, text, text);
    }

    private static PacketValueRead Hex(LiteralValueItem item)
    {
        try
        {
            var hex = ProtocolToolbox.ToHex(ProtocolToolbox.ParseHex(item.Content));
            return new PacketValueRead(0, 0, hex, hex);
        }
        catch (FormatException ex)
        {
            throw new FormatException($"简单值「{item.Name}」的内容不能按 Hex 解析：{ex.Message}");
        }
    }

    private PacketValueRead Expression(ExpressionValueItem item)
    {
        var text = ValueExpression.Evaluate(item.Expression, Resolve);
        return new PacketValueRead(0, 0, text, text);
    }
}

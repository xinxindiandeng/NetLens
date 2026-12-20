namespace NetLens.Modules.Filtering;

using System.Globalization;
using NetLens.Kernel.Contracts;
using NetLens.Kernel.Errors;
using NetLens.Kernel.Models;
using NetLens.Kernel.Primitives;

/// <summary>字段求值结果类别。</summary>
public enum FieldValueKind
{
    String,
    Number,
    Boolean,
    IpAddress,
}

/// <summary>字段求值结果。</summary>
public readonly record struct FieldValue(FieldValueKind Kind, string Text, double Number = 0, bool Boolean = false)
{
    /// <summary>字符串值。</summary>
    public static FieldValue FromString(string text) => new(FieldValueKind.String, text);

    /// <summary>数值。</summary>
    public static FieldValue FromNumber(double number) =>
        new(FieldValueKind.Number, number.ToString("R", CultureInfo.InvariantCulture), number);

    /// <summary>布尔值。</summary>
    public static FieldValue FromBoolean(bool value) =>
        new(FieldValueKind.Boolean, value ? "true" : "false", Boolean: value);

    /// <summary>IP 地址（文本形式）。</summary>
    public static FieldValue FromIp(string text) => new(FieldValueKind.IpAddress, text);
}

/// <summary>字段值集合（无分配；最多两个值，用于 <c>tcp.port</c> 这类双向字段）。</summary>
public readonly record struct FieldValueList(FieldValue First, FieldValue Second, int Count)
{
    /// <summary>单值。</summary>
    public static FieldValueList Single(FieldValue value) => new(value, default, 1);

    /// <summary>双值（如源端口/目的端口）。</summary>
    public static FieldValueList Pair(FieldValue first, FieldValue second) => new(first, second, 2);

    /// <summary>按索引取值（0 或 1）。</summary>
    public FieldValue this[int index] => index == 0 ? First : Second;
}

/// <summary>过滤字段元数据。</summary>
public sealed record FilterField(string Name, FieldType Type, string? Parent = null, bool IsGenerated = false);

/// <summary>字段访问器：求值成功返回 true 并给出值；字段不适用于当前包时返回 false。</summary>
public delegate bool FieldAccessor(FilterEvalContext ctx, out FieldValueList values);

/// <summary>字段注册项（含归属，便于插件卸载时批量注销）。</summary>
public sealed record FieldRegistration(FilterField Field, FieldAccessor Accessor, object? Owner = null);

/// <summary>过滤字段注册表：按名称（忽略大小写）解析字段与访问器。</summary>
public sealed class FilterFieldRegistry
{
    private readonly Dictionary<string, FieldRegistration> _fields = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>全部已注册字段。</summary>
    public IReadOnlyList<FilterField> All
    {
        get
        {
            var list = new List<FilterField>(_fields.Count);
            foreach (var registration in _fields.Values)
            {
                list.Add(registration.Field);
            }

            return list;
        }
    }

    /// <summary>注册字段；重名抛 <c>filter.field.duplicate</c>。</summary>
    public void Register(FilterField field, FieldAccessor accessor, object? owner = null)
    {
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(accessor);
        if (!_fields.TryAdd(field.Name, new FieldRegistration(field, accessor, owner)))
        {
            throw new NetLensException(new ErrorInfo(ErrorKind.Validation, "filter.field.duplicate", $"过滤字段重复注册：{field.Name}。"));
        }
    }

    /// <summary>按归属注销字段。</summary>
    public void Unregister(object owner)
    {
        List<string>? names = null;
        foreach (var pair in _fields)
        {
            if (ReferenceEquals(pair.Value.Owner, owner))
            {
                (names ??= []).Add(pair.Key);
            }
        }

        if (names is null)
        {
            return;
        }

        foreach (var name in names)
        {
            _fields.Remove(name);
        }
    }

    /// <summary>按名称解析字段与访问器。</summary>
    public bool TryResolve(string name, out FilterField field, out FieldAccessor accessor)
    {
        if (_fields.TryGetValue(name, out var registration))
        {
            field = registration.Field;
            accessor = registration.Accessor;
            return true;
        }

        field = null!;
        accessor = null!;
        return false;
    }
}

namespace NetLens.Kernel.Models;

using System.Collections;
using System.Text;

/// <summary>有序多值 HTTP 头：名称不区分大小写，保留原始大小写与加入顺序。</summary>
public sealed class HttpHeaders : IEnumerable<KeyValuePair<string, string>>
{
    private readonly List<KeyValuePair<string, string>> _entries = [];

    /// <summary>头条目数量（重复头按多条计）。</summary>
    public int Count => _entries.Count;

    /// <summary>取指定名称的首个值；不存在返回 <c>null</c>。</summary>
    public string? Get(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        foreach (var entry in _entries)
        {
            if (string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                return entry.Value;
            }
        }

        return null;
    }

    /// <summary>取指定名称的全部值（按加入顺序）。</summary>
    public IReadOnlyList<string> GetAll(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var values = new List<string>();
        foreach (var entry in _entries)
        {
            if (string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase))
            {
                values.Add(entry.Value);
            }
        }

        return values;
    }

    /// <summary>是否包含指定名称的头。</summary>
    public bool Contains(string name) => Get(name) is not null;

    /// <summary>设置头：先移除同名全部条目，再追加一条。</summary>
    public void Set(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Remove(name);
        _entries.Add(new KeyValuePair<string, string>(name, value ?? string.Empty));
    }

    /// <summary>追加一条头（保留同名多条）。</summary>
    public void Add(string name, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _entries.Add(new KeyValuePair<string, string>(name, value ?? string.Empty));
    }

    /// <summary>移除指定名称的全部条目；返回是否移除了至少一条。</summary>
    public bool Remove(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return _entries.RemoveAll(entry => string.Equals(entry.Key, name, StringComparison.OrdinalIgnoreCase)) > 0;
    }

    /// <summary>按 HTTP 报文格式输出（每行 <c>Name: Value\r\n</c>）。</summary>
    public string ToRawString()
    {
        var builder = new StringBuilder();
        foreach (var entry in _entries)
        {
            builder.Append(entry.Key).Append(": ").Append(entry.Value).Append("\r\n");
        }

        return builder.ToString();
    }

    /// <inheritdoc />
    public IEnumerator<KeyValuePair<string, string>> GetEnumerator() => _entries.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

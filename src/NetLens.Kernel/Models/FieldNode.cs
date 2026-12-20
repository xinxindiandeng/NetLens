namespace NetLens.Kernel.Models;

/// <summary>协议字段节点（不可变）。</summary>
public sealed record FieldNode(
    string FilterName,
    string DisplayName,
    int Offset,
    int Length,
    FieldType Type,
    object? Value,
    string DisplayValue,
    string? FilterLiteral = null,
    bool IsGenerated = false,
    bool IsSensitive = false);

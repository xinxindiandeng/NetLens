namespace NetLens.Modules.Classification;

/// <summary>着色规则：显示过滤器表达式 + 前景/背景色 + 优先级（数值越大越先匹配）。</summary>
public sealed record ColorRule(
    Guid Id,
    string Name,
    string FilterExpression,
    string Background,
    string Foreground,
    int Priority,
    bool Enabled = true);

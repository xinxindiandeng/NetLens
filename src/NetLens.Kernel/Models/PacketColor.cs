namespace NetLens.Kernel.Models;

/// <summary>包着色（前景/背景与命中规则）。</summary>
public sealed record PacketColor(
    string Background,
    string Foreground,
    string RuleId);

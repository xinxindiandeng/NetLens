namespace NetLens.Kernel.Models;

/// <summary>命中区间（<see cref="Offset"/> 相对于所属片段或缓冲区的起始位置，<see cref="Length"/> 为字节/字符长度）。</summary>
public readonly record struct MatchSpan(int Offset, int Length);

namespace NetLens.Kernel.Binary;

/// <summary>字节查看器三列表头（偏移 / Hex / 文本）。</summary>
public readonly record struct HexColumnHeaders(string Offset, string Hex, string Text);

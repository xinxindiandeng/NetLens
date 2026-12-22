namespace NetLens.Kernel.Models;

/// <summary>断点放行时提交的修改（应用平面语义字段；空字段表示保持原值）。</summary>
/// <param name="Method">改后的 HTTP 方法。</param>
/// <param name="Url">改后的 URL。</param>
/// <param name="Headers">改后的头文本（每行 <c>Name: Value</c>）。</param>
/// <param name="Body">改后的正文文本。</param>
public sealed record BreakpointEdit(
    string? Method = null,
    string? Url = null,
    string? Headers = null,
    string? Body = null);

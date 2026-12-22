namespace NetLens.Kernel.Models;

/// <summary>HTTP 头匹配条件。</summary>
/// <param name="Name">头名称（不区分大小写）。</param>
/// <param name="ValuePattern">值匹配模式（字面量或正则；可空表示仅要求头存在）。</param>
/// <param name="IsRegex"><c>true</c> 时 <see cref="ValuePattern"/> 按正则解释。</param>
/// <param name="MustExist"><c>false</c> 表示断言头不存在（此时忽略 <see cref="ValuePattern"/>）。</param>
public sealed record HeaderCondition(
    string Name,
    string? ValuePattern = null,
    bool IsRegex = false,
    bool MustExist = true);

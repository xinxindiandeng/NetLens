namespace NetLens.Kernel.Models;

using System.Text.Json;

/// <summary>规则动作描述（数据驱动，替代动作类继承；由动作处理器按 <see cref="Type"/> 分派）。</summary>
/// <param name="Type">动作类型标识（如 <c>rewrite-request</c>、<c>mock-response</c>）。</param>
/// <param name="Parameters">动作参数 JSON。</param>
/// <param name="Enabled">是否启用该动作（禁用的动作不参与校验与执行）。</param>
public sealed record ActionDescriptor(
    string Type,
    JsonElement Parameters = default,
    bool Enabled = true);

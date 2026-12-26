namespace NetLens.Application.Dto;

/// <summary>规则面板里的一条规则（拦截 / 修改 / 回复 / 重定向面板共用；字段值顺序同面板表单）。</summary>
/// <param name="Id">规则标识。</param>
/// <param name="Name">规则名。</param>
/// <param name="Values">表单字段值（与面板字段顺序一致）。</param>
/// <param name="Priority">优先级（数值越大越先评估）。</param>
/// <param name="Enabled">是否启用。</param>
/// <param name="Hits">当前会话累计命中次数。</param>
public sealed record RulePanelRuleDto(
    Guid Id,
    string Name,
    IReadOnlyList<string> Values,
    int Priority,
    bool Enabled,
    long Hits);
